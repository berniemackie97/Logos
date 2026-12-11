using System.Globalization;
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
               integration serve --enable-component-listener --root <root> [--discovery <file>] [--port <n>]
               integration grant create --root <root> --expires-days <n> --source <id> [--source <id>...] --confirm <id> [--confirm <id>...]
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
        string discovery = options.TryGetValue("discovery", out List<string>? given) ? given.Single() : FixtureDriver.DiscoveryFile(root);
        int port = options.TryGetValue("port", out List<string>? ports) ? int.Parse(ports.Single(), CultureInfo.InvariantCulture) : 0;
        await using ComponentListener listener = await ComponentListener.StartAsync(root.Path, discovery, port, clock, cancellationToken);
        Console.Out.WriteLine(JsonSerializer.Serialize(listener.Discovery, Wire.Json));
        await listener.WaitForShutdownAsync(cancellationToken);
        return 0;
    }

    private static async Task<int> GrantAsync(string verb, Dictionary<string, List<string>> options, TimeProvider clock)
    {
        FixtureRoot root = FixtureRoot.Validate(Single(options, "root"));
        ComponentGrantStore grants = root.OpenGrants(clock);
        switch (verb)
        {
            case "create":
                Guid[] ids = [.. options.GetValueOrDefault("source", []).Select(Guid.Parse)];
                await FixtureDriver.RefreshGrantableAsync(root, grants, clock);
                IReadOnlyList<GrantableSource> available = grants.GrantableSources();
                foreach (Guid id in ids)
                {
                    GrantableSource source = available.SingleOrDefault(candidate => candidate.SourceId == id)
                        ?? throw new ArgumentException($"Source {id:D} is not available to grant.");
                    Console.Error.WriteLine($"{source.SourceId:D}  {source.Title}");
                }

                // Each source must be confirmed by id after its title was shown; there is no "all".
                string[] confirmed = [.. options.GetValueOrDefault("confirm", [])];
                if (ids.Length == 0 || ids.Any(id => !confirmed.Contains(id.ToString("D"))) || confirmed.Length != ids.Length)
                {
                    throw new InvalidOperationException("Confirm exactly the sources listed, each with --confirm <id>.");
                }

                int days = int.Parse(Single(options, "expires-days"), CultureInfo.InvariantCulture);
                (Guid grantId, string code) = grants.CreateGrant(ids, clock.GetUtcNow().AddDays(days));
                Console.Out.WriteLine(JsonSerializer.Serialize(new
                {
                    grantId,
                    bundle = new { contract = "knowledge/1", certificate = grants.CertificatePem(), code }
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
