using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Praxis.Application.Documents;
using Praxis.Application.Text;
using Praxis.Domain.Originals;
using Praxis.Domain.Policy;
using Praxis.Infrastructure.Persistence;
using Praxis.Infrastructure.Persistence.Integration;

namespace Praxis.Api.Integration;

/// <summary>
/// Fixture administration for acceptance runs: <c>driver &lt;verb&gt; &lt;json&gt;</c> prints one JSON object.
/// Every verb but <c>create-root</c> validates the root first. Sources change only while the listener is
/// stopped, because the catalog has one owner; grant verbs work either way.
/// </summary>
public static class FixtureDriver
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    public static async Task<object> RunAsync(string verb, JsonElement arguments, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (verb == "create-root")
        {
            string root = Path.Combine(Text(arguments, "base"), "root");
            FixtureRoot.Create(root, clock);
            return new { root };
        }

        FixtureRoot fixture = FixtureRoot.Validate(Text(arguments, "root"));
        return verb switch
        {
            "add" => await WithCatalog(fixture, clock, catalog => AddAsync(fixture, catalog, Text(arguments, "file"), Text(arguments, "name"), cancellationToken)),
            "edit" => await WithCatalog(fixture, clock, catalog => EditAsync(catalog, Id(arguments, "sourceId"), Text(arguments, "append"), cancellationToken)),
            "rename" => await WithCatalog(fixture, clock, catalog => Task.FromResult(Rename(catalog, Id(arguments, "sourceId"), Text(arguments, "suffix")))),
            // Logos keeps every revision of a source and never deletes it; removal is revocation.
            "remove" or "revoke" => await WithCatalog(fixture, clock, catalog => Task.FromResult(Revoke(catalog, Id(arguments, "sourceId")))),
            "deny" => await WithCatalog(fixture, clock, catalog => Task.FromResult(Deny(catalog, Id(arguments, "sourceId")))),
            "grant" => await GrantAsync(fixture, clock, arguments),
            "ungrant" => new { removed = fixture.OpenGrants(clock).RemoveSource(Id(arguments, "grantId"), Id(arguments, "sourceId")) },
            "revoke-grant" => new { revoked = fixture.OpenGrants(clock).Revoke(Id(arguments, "grantId")) },
            "start" => await StartAsync(fixture, cancellationToken),
            "stop" => Stop(fixture),
            _ => throw new ArgumentException("Unknown verb.")
        };
    }

    /// <summary>Creates a grant over exactly these sources after the owner (here, the driver's caller) named each one.</summary>
    internal static async Task<object> GrantAsync(FixtureRoot fixture, TimeProvider clock, JsonElement arguments)
    {
        ComponentGrantStore grants = fixture.OpenGrants(clock);
        Guid[] ids = [.. arguments.GetProperty("sourceIds").EnumerateArray().Select(element => Guid.Parse(element.GetString()!))];
        await RefreshGrantableAsync(fixture, grants, clock);
        HashSet<Guid> grantable = [.. grants.GrantableSources().Select(source => source.SourceId)];
        if (ids.Any(id => !grantable.Contains(id)))
        {
            throw new ArgumentException("A named source is not available to grant.");
        }

        (_, string code) = grants.CreateGrant(ids, clock.GetUtcNow().AddDays(1));
        return new { bundle = new { contract = "knowledge/1", certificate = grants.CertificatePem(), code } };
    }

    /// <summary>With the listener stopped the catalog is free and the list is refreshed; otherwise the listener's list stands.</summary>
    internal static Task RefreshGrantableAsync(FixtureRoot fixture, ComponentGrantStore grants, TimeProvider clock)
    {
        try
        {
            using SqliteCatalog catalog = fixture.OpenCatalog(clock);
            grants.PublishGrantableSources(catalog.Scoped.GrantableSources());
        }
        catch (IOException)
        {
            // The listener holds the catalog and published its list when it started.
        }

        return Task.CompletedTask;
    }

    private static async Task<object> StartAsync(FixtureRoot fixture, CancellationToken cancellationToken)
    {
        string discovery = DiscoveryFile(fixture);
        if (fixture.IsServed())
        {
            throw new InvalidOperationException("The listener is already running.");
        }

        // A record with no process holding the fixture was left by a crash.
        File.Delete(discovery);

        string assembly = typeof(FixtureDriver).Assembly.Location;
        string host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        ProcessStartInfo start = new(host)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string argument in new[] { assembly, "integration", "serve", "--enable-component-listener", "--root", fixture.Path, "--discovery", discovery })
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("The listener did not start.");
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Wait);
        while (!File.Exists(discovery))
        {
            if (process.HasExited)
            {
                throw new InvalidOperationException("The listener exited while starting.");
            }

            await Task.Delay(100, timeout.Token);
        }

        return new { discovery = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(discovery, timeout.Token)) };
    }

    private static object Stop(FixtureRoot fixture)
    {
        string discovery = DiscoveryFile(fixture);
        if (File.Exists(discovery) && !fixture.IsServed())
        {
            // Nothing holds the fixture, so the record is stale and its process id may now belong to anything.
            File.Delete(discovery);
        }
        else if (File.Exists(discovery))
        {
            JsonElement record = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(discovery));
            int processId = record.GetProperty("processId").GetInt32();
            DateTimeOffset startedAt = DateTimeOffset.Parse(record.GetProperty("startedAt").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            try
            {
                using Process process = Process.GetProcessById(processId);
                TimeSpan age = startedAt - process.StartTime.ToUniversalTime();
                if (age < TimeSpan.FromSeconds(-1) || age > TimeSpan.FromMinutes(2))
                {
                    throw new InvalidOperationException("The discovery record does not match the process serving this fixture.");
                }

                process.Kill();
                if (!process.WaitForExit(Wait))
                {
                    throw new TimeoutException("The listener did not stop.");
                }
            }
            catch (ArgumentException)
            {
                // Already gone.
            }

            File.Delete(discovery);
        }

        return new { stopped = true };
    }

    internal static string DiscoveryFile(FixtureRoot fixture) => Path.Combine(fixture.IntegrationDirectory, "logos.json");

    private static async Task<object> AddAsync(FixtureRoot fixture, SqliteCatalog catalog, string file, string name, CancellationToken cancellationToken)
    {
        string path = Path.Combine(fixture.SourceDirectory, Path.GetFileName(name));

        // Copied through a new owner-only file: File.Copy would keep the source's wider mode.
        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using (FileStream destination = new(path, options))
        await using (FileStream source = File.OpenRead(file))
        {
            await source.CopyToAsync(destination, cancellationToken);
        }

        return await CaptureAsync(catalog, path, cancellationToken);
    }

    private static async Task<object> EditAsync(SqliteCatalog catalog, Guid sourceId, string append, CancellationToken cancellationToken)
    {
        string path = catalog.Sources.ReadProvenance(sourceId)?.Locator ?? throw new ArgumentException("Unknown source.");
        await File.AppendAllTextAsync(path, append, cancellationToken);
        return await CaptureAsync(catalog, path, cancellationToken);
    }

    private static object Rename(SqliteCatalog catalog, Guid sourceId, string suffix)
    {
        string path = catalog.Sources.ReadProvenance(sourceId)?.Locator ?? throw new ArgumentException("Unknown source.");
        string renamed = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + suffix + Path.GetExtension(path));
        string digest = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        File.Move(path, renamed);
        return new { relocated = catalog.Sources.RelocateObservedFile(path, renamed, digest) };
    }

    private static object Revoke(SqliteCatalog catalog, Guid sourceId) => new { revoked = catalog.Sources.Revoke(sourceId) };

    private static object Deny(SqliteCatalog catalog, Guid sourceId)
    {
        SourceCategory? current = catalog.Policy.ReadCategory(sourceId);
        catalog.Policy.SaveCategory(new SourceCategory(sourceId, current?.Category ?? DataCategories.Unclassified, SourceCategory.OwnerOrigin, true));
        return new { denied = true };
    }

    private static async Task<object> CaptureAsync(SqliteCatalog catalog, string path, CancellationToken cancellationToken)
    {
        await using FileStream stream = File.OpenRead(path);
        CapturedOriginal captured = await catalog.Originals.CaptureFileAsync(path, stream, 4 * 1024 * 1024,
            Guid.NewGuid().ToString("N"), cancellationToken: cancellationToken);
        TextExtractionHandler handler = new(catalog.Text, catalog.Originals, catalog.Processing, new DocumentReaders([new PlainTextReader()]));
        while (catalog.Processing.TryClaim(handler.LeaseDuration, processorKey: handler.ProcessorKey) is { } lease)
        {
            await handler.ProcessAsync(lease, cancellationToken);
        }

        string content = catalog.Text.Read(captured.ItemId, captured.Revision)?.Content ?? throw new InvalidOperationException("The text was not extracted.");
        return new
        {
            sourceId = captured.SourceId.ToString("D"),
            itemId = captured.ItemId.ToString("D"),
            revisionId = captured.Revision,
            sourceDigest = captured.Sha256,
            textDigest = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(content)))
        };
    }

    private static async Task<object> WithCatalog(FixtureRoot fixture, TimeProvider clock, Func<SqliteCatalog, Task<object>> work)
    {
        using SqliteCatalog catalog = fixture.OpenCatalog(clock);
        return await work(catalog);
    }

    private static string Text(JsonElement arguments, string name) => arguments.GetProperty(name).GetString() ?? throw new ArgumentException(name);

    private static Guid Id(JsonElement arguments, string name) => Guid.ParseExact(Text(arguments, name), "D");
}
