using System.Text.Json;
using Praxis.Api.Integration;
using Xunit;

namespace Praxis.Api.Tests.Integration;

[Collection("Console")]
public sealed class GrantReviewTests
{
    [Fact]
    public async Task CreationFollowsAReviewOfExactlyTheseSourcesAndTitles()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron\n"), ("b.md", "lime\n"));
        string a = harness.SourceId("a.md").ToString("D");
        string b = harness.SourceId("b.md").ToString("D");

        (int Status, string Output, string Error) review = await Run("grant", "review", "--root", harness.Root.Path, "--expires-days", "7", "--source", a, "--source", b);
        Assert.Equal(0, review.Status);
        Assert.Contains("a.md", review.Error, StringComparison.Ordinal);
        Assert.Contains("b.md", review.Error, StringComparison.Ordinal);
        string confirmation = Confirmation(review);

        // No code, a wrong code, and a code for different sources are all refused.
        Assert.Equal(1, (await Run("grant", "create", "--root", harness.Root.Path, "--expires-days", "7", "--source", a, "--source", b)).Status);
        Assert.Equal(1, (await Run("grant", "create", "--root", harness.Root.Path, "--expires-days", "7", "--source", a, "--source", b,
            "--confirmation", new string('0', 32))).Status);
        Assert.Equal(1, (await Run("grant", "create", "--root", harness.Root.Path, "--expires-days", "7", "--source", a,
            "--confirmation", confirmation)).Status);
        Assert.Empty(harness.Root.OpenGrants(harness.Clock).List());

        // Repeated and unknown sources never get as far as a code.
        Assert.Equal(1, (await Run("grant", "review", "--root", harness.Root.Path, "--expires-days", "7", "--source", a, "--source", a)).Status);
        Assert.Equal(1, (await Run("grant", "review", "--root", harness.Root.Path, "--expires-days", "7", "--source", Guid.NewGuid().ToString("D"))).Status);

        (int Status, string Output, string Error) created = await Run("grant", "create", "--root", harness.Root.Path, "--expires-days", "7",
            "--source", b, "--source", a, "--confirmation", confirmation);
        Assert.Equal(0, created.Status);
        Assert.Single(harness.Root.OpenGrants(harness.Clock).List());
    }

    [Fact]
    public async Task ATitleThatChangedAfterTheReviewInvalidatesItsConfirmation()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron\n"));
        string a = harness.SourceId("a.md").ToString("D");
        var review = await Run("grant", "review", "--root", harness.Root.Path, "--expires-days", "7", "--source", a);
        string confirmation = Confirmation(review);

        await harness.Verb("rename", new { root = harness.Root.Path, sourceId = a, suffix = "-renamed" });

        Assert.Equal(1, (await Run("grant", "create", "--root", harness.Root.Path, "--expires-days", "7", "--source", a,
            "--confirmation", confirmation)).Status);
        Assert.Empty(harness.Root.OpenGrants(harness.Clock).List());
    }

    [Fact]
    public async Task AConfirmationIsOnlyForTheLifetimeItWasReviewedWithAndWorksOnce()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron\n"));
        string a = harness.SourceId("a.md").ToString("D");
        var review = await Run("grant", "review", "--root", harness.Root.Path, "--expires-days", "7", "--source", a);
        string confirmation = Confirmation(review);

        // A longer lifetime than the one the owner saw is a different request.
        Assert.Equal(1, (await Run("grant", "create", "--root", harness.Root.Path, "--expires-days", "30", "--source", a,
            "--confirmation", confirmation)).Status);
        Assert.Equal(0, (await Run("grant", "create", "--root", harness.Root.Path, "--expires-days", "7", "--source", a,
            "--confirmation", confirmation)).Status);

        // The same confirmation cannot make a second grant, because a grant now exists that it did not account for.
        Assert.Equal(1, (await Run("grant", "create", "--root", harness.Root.Path, "--expires-days", "7", "--source", a,
            "--confirmation", confirmation)).Status);
        Assert.Single(harness.Root.OpenGrants(harness.Clock).List());
    }

    [Fact]
    public async Task AConfirmationExpiresAfterTenMinutes()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron\n"));
        string a = harness.SourceId("a.md").ToString("D");
        ManualClock clock = new(DateTimeOffset.UtcNow);
        var review = await Run(clock, "grant", "review", "--root", harness.Root.Path, "--expires-days", "7", "--source", a);
        string confirmation = Confirmation(review);

        clock.Now += TimeSpan.FromMinutes(11);
        Assert.Equal(1, (await Run(clock, "grant", "create", "--root", harness.Root.Path, "--expires-days", "7", "--source", a,
            "--confirmation", confirmation)).Status);

        clock.Now -= TimeSpan.FromMinutes(5);
        Assert.Equal(0, (await Run(clock, "grant", "create", "--root", harness.Root.Path, "--expires-days", "7", "--source", a,
            "--confirmation", confirmation)).Status);
    }

    [Fact]
    public async Task TheDiscoveryFileCannotBeRedirected()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron\n"));
        (int status, _, string error) = await Run("serve", "--enable-component-listener", "--root", harness.Root.Path,
            "--discovery", Path.Combine(Path.GetTempPath(), "elsewhere.json"));

        Assert.Equal(1, status);
        Assert.Contains("integration/logos.json", error.Replace('\\', '/'), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ReviewFailureDiagnosticsNeverPrintCommandCredentials(int status)
    {
        const string secret = "synthetic-secret-do-not-log";
        var failure = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => Confirmation((status,
            "info: unrelated host output " + secret, "unknown failure containing " + secret)));
        Assert.Contains($"exit={status}", failure.Message, StringComparison.Ordinal);
        Assert.Contains("stdout=host-log", failure.Message, StringComparison.Ordinal);
        Assert.Contains("stderr=other", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, failure.Message, StringComparison.Ordinal);
    }

    private static string Confirmation((int Status, string Output, string Error) result)
    {
        string outputKind = result.Output.TrimStart().StartsWith("info:", StringComparison.Ordinal) ? "host-log"
            : string.IsNullOrWhiteSpace(result.Output) ? "empty" : "present";
        string errorKind = result.Error.Contains("private", StringComparison.OrdinalIgnoreCase) ? "private-storage"
            : result.Error.Contains("revision key", StringComparison.OrdinalIgnoreCase) ? "revision-key"
            : result.Error.Contains("not available to grant", StringComparison.Ordinal) ? "source-selection"
            : string.IsNullOrWhiteSpace(result.Error) ? "empty" : "other";
        string diagnostics = $"grant review exit={result.Status}; stdout={outputKind} ({result.Output.Length} chars); " +
            $"stderr={errorKind} ({result.Error.Length} chars). Raw output omitted to protect confirmation and pairing secrets.";
        Assert.True(result.Status == 0, diagnostics);
        JsonElement review;
        try
        {
            review = JsonSerializer.Deserialize<JsonElement>(result.Output);
        }
        catch (JsonException exception)
        {
            throw new Xunit.Sdk.XunitException($"{diagnostics} Invalid JSON at line {exception.LineNumber}, byte {exception.BytePositionInLine}.");
        }
        Assert.True(review.ValueKind == JsonValueKind.Object && review.TryGetProperty("confirmation", out var value) &&
            value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(value.GetString()), diagnostics);
        return review.GetProperty("confirmation").GetString()!;
    }

    private static Task<(int Status, string Output, string Error)> Run(params string[] arguments) => Run(TimeProvider.System, arguments);

    private static async Task<(int Status, string Output, string Error)> Run(TimeProvider clock, params string[] arguments)
    {
        StringWriter output = new();
        StringWriter error = new();
        TextWriter previousOut = Console.Out;
        TextWriter previousError = Console.Error;
        Console.SetOut(output);
        Console.SetError(error);
        try
        {
            int status = await IntegrationCommands.RunAsync(arguments, clock, default);
            return (status, output.ToString(), error.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }
}
