using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Praxis.Application.Integration;
using Praxis.Infrastructure.Persistence.Integration;

namespace Praxis.Api.Integration;

/// <summary>
/// The owner's commands for component grants: <c>integration &lt;command&gt;</c>. Nothing here is reachable
/// from the listener. Secrets are printed once, to the caller's own terminal.
/// </summary>
public static class IntegrationCommands
{
    private const string Usage = """
        usage: integration fixture create <root>
               integration serve --enable-component-listener --root <root> [--discovery <file>] [--port <n>] [--instance <32 hex>]
               integration grant review --root <root> --source <id> [--source <id>...]
               integration grant create --root <root> --expires-days <n> --source <id> [--source <id>...] --confirmation <code>
               integration grant list --root <root>
               integration grant remove-source --root <root> --grant <id> --source <id>
               integration grant revoke --root <root> --grant <id>
               integration revision-key rotate --root <root>
               integration driver <verb> <json>
        """;

    public static async Task<int> RunAsync(string[] args, TimeProvider clock, CancellationToken cancellationToken)
    {
        try
        {
            return await DispatchAsync(args, clock, cancellationToken);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or InvalidDataException
            or IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or FormatException)
        {
            // The message names the problem, never a secret or a source's content.
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static async Task<int> DispatchAsync(string[] args, TimeProvider clock, CancellationToken cancellationToken)
    {
        switch (args)
        {
            case ["fixture", "create", var root]:
                Console.Out.WriteLine(JsonSerializer.Serialize(new { root = FixtureRoot.Create(root, clock).Path }));
                return 0;
            case ["driver", var verb, var json]:
                Console.Out.WriteLine(JsonSerializer.Serialize(
                    await FixtureDriver.RunAsync(verb, JsonSerializer.Deserialize<JsonElement>(json), clock, cancellationToken)));
                return 0;
            case ["serve", ..]:
                return await ServeAsync(Options(args[1..]), clock, cancellationToken);
            case ["grant", var verb, ..]:
                return await GrantAsync(verb, Options(args[2..]), clock);
            case ["revision-key", "rotate", ..]:
                FixtureRoot.Validate(Single(Options(args[2..]), "root")).OpenGrants(clock).RotateRevisionKey();
                Console.Out.WriteLine("The revision key was rotated. Every authorization revision has changed.");
                return 0;
            default:
                await Console.Error.WriteLineAsync(Usage);
                return 2;
        }
    }

    private static async Task<int> ServeAsync(Dictionary<string, List<string>> options, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!options.ContainsKey("enable-component-listener"))
        {
            throw new InvalidOperationException("The component listener is off unless --enable-component-listener is given.");
        }

        FixtureRoot root = FixtureRoot.Validate(Single(options, "root"));
        string discovery = FixtureDriver.DiscoveryFile(root);
        if (options.TryGetValue("discovery", out List<string>? given) && (given.Count != 1 || Path.GetFullPath(given[0]) != discovery))
        {
            throw new ArgumentException("The discovery file is always the fixture's own integration/logos.json.");
        }

        int port = options.TryGetValue("port", out List<string>? ports) ? int.Parse(ports.Single(), CultureInfo.InvariantCulture) : 0;
        string instance = options.TryGetValue("instance", out List<string>? named) && named.Count == 1 && ListenerLifecycle.IsInstance(named[0])
            ? named[0] : ListenerLifecycle.NewInstance();
        using CancellationTokenSource shutdown = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ListenerLifecycle.Publish(root, instance, clock);
        try
        {
            await using ComponentListener listener = await ComponentListener.StartAsync(root.Path, discovery, port, clock, shutdown.Token);
            Console.Out.WriteLine(JsonSerializer.Serialize(listener.Discovery, Wire.Json));
            Task watcher = ListenerLifecycle.WatchForStopAsync(root, instance, shutdown.Token);
            Task stopped = listener.WaitForShutdownAsync(shutdown.Token);
            await Task.WhenAny(watcher, stopped);
            await shutdown.CancelAsync();
            await Task.WhenAll(watcher, stopped);
            return 0;
        }
        finally
        {
            ListenerLifecycle.Retire(root, instance);
        }
    }

    private static async Task<int> GrantAsync(string verb, Dictionary<string, List<string>> options, TimeProvider clock)
    {
        FixtureRoot root = FixtureRoot.Validate(Single(options, "root"));
        ComponentGrantStore grants = root.OpenGrants(clock);
        switch (verb)
        {
            case "review":
                (IReadOnlyList<GrantableSource> reviewed, string code) = Review(grants, await ListedAsync(root, grants, clock, options));
                foreach (GrantableSource source in reviewed)
                {
                    Console.Error.WriteLine($"{source.SourceId:D}  {source.Title}");
                }

                Console.Out.WriteLine(JsonSerializer.Serialize(new
                {
                    sources = reviewed.Select(source => new { sourceId = source.SourceId.ToString("D"), source.Title }),
                    confirmation = code
                }));
                return 0;
            case "create":
                // Creation needs the code printed by the review of exactly these sources and these titles; a
                // source that was renamed since, or one that was never reviewed, fails. There is no "all".
                (IReadOnlyList<GrantableSource> chosen, string expected) = Review(grants, await ListedAsync(root, grants, clock, options));
                if (!options.TryGetValue("confirmation", out List<string>? given) || given.Count != 1 ||
                    !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(given[0]), Encoding.ASCII.GetBytes(expected)))
                {
                    throw new InvalidOperationException("Review the sources first and pass the confirmation it printed, for exactly these sources and titles.");
                }

                int days = int.Parse(Single(options, "expires-days"), CultureInfo.InvariantCulture);
                (Guid grantId, string pairing) = grants.CreateGrant([.. chosen.Select(source => source.SourceId)], clock.GetUtcNow().AddDays(days));
                Console.Out.WriteLine(JsonSerializer.Serialize(new
                {
                    grantId,
                    bundle = new { contract = "knowledge/1", certificate = grants.CertificatePem(), code = pairing }
                }));
                return 0;
            case "list":
                Console.Out.WriteLine(JsonSerializer.Serialize(grants.List()));
                return 0;
            case "remove-source":
                Console.Out.WriteLine(JsonSerializer.Serialize(new
                {
                    removed = grants.RemoveSource(Guid.Parse(Single(options, "grant")), Guid.Parse(Single(options, "source")))
                }));
                return 0;
            case "revoke":
                Console.Out.WriteLine(JsonSerializer.Serialize(new { revoked = grants.Revoke(Guid.Parse(Single(options, "grant"))) }));
                return 0;
            default:
                throw new ArgumentException("Unknown grant command.");
        }
    }

    /// <summary>The sources named with --source, each as it is currently listed; an unknown or repeated one is refused.</summary>
    private static async Task<IReadOnlyList<GrantableSource>> ListedAsync(FixtureRoot root, ComponentGrantStore grants, TimeProvider clock,
        Dictionary<string, List<string>> options)
    {
        Guid[] ids = [.. options.GetValueOrDefault("source", []).Select(Guid.Parse)];
        if (ids.Length is 0 or > ComponentGrantStore.MaximumSources || ids.Distinct().Count() != ids.Length)
        {
            throw new ArgumentException($"Name between 1 and {ComponentGrantStore.MaximumSources} distinct sources with --source.");
        }

        await FixtureDriver.RefreshGrantableAsync(root, grants, clock);
        IReadOnlyList<GrantableSource> available = grants.GrantableSources();
        return [.. ids.Select(id => available.SingleOrDefault(candidate => candidate.SourceId == id)
            ?? throw new ArgumentException($"Source {id:D} is not available to grant."))];
    }

    /// <summary>A code that binds the sources and the titles shown to the owner, so creation can only follow that review.</summary>
    internal static (IReadOnlyList<GrantableSource> Sources, string Confirmation) Review(ComponentGrantStore grants, IReadOnlyList<GrantableSource> sources)
    {
        GrantableSource[] ordered = [.. sources.OrderBy(source => source.SourceId)];
        string text = "grant-review-v1\n" + string.Join('\n', ordered.Select(source => $"{source.SourceId:D}\t{source.Title}"));
        byte[] mac = HMACSHA256.HashData(grants.RevisionKey(), Encoding.UTF8.GetBytes(text));
        return (ordered, Convert.ToHexStringLower(mac)[..32]);
    }

    private static Dictionary<string, List<string>> Options(string[] args)
    {
        Dictionary<string, List<string>> options = new(StringComparer.Ordinal);
        for (int index = 0; index < args.Length; index++)
        {
            if (!args[index].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException("Unexpected argument.");
            }

            string name = args[index][2..];
            string? value = index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal) ? args[++index] : null;
            if (!options.TryGetValue(name, out List<string>? values))
            {
                options[name] = values = [];
            }

            if (value is not null)
            {
                values.Add(value);
            }
        }

        return options;
    }

    private static string Single(Dictionary<string, List<string>> options, string name) =>
        options.TryGetValue(name, out List<string>? values) && values.Count == 1 ? values[0] : throw new ArgumentException($"--{name} is required once.");
}
