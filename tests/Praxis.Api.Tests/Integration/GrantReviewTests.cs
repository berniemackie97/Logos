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
        string confirmation = JsonSerializer.Deserialize<JsonElement>(review.Output).GetProperty("confirmation").GetString()!;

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
        (_, string output, _) = await Run("grant", "review", "--root", harness.Root.Path, "--expires-days", "7", "--source", a);
        string confirmation = JsonSerializer.Deserialize<JsonElement>(output).GetProperty("confirmation").GetString()!;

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
        (_, string output, _) = await Run("grant", "review", "--root", harness.Root.Path, "--expires-days", "7", "--source", a);
        string confirmation = JsonSerializer.Deserialize<JsonElement>(output).GetProperty("confirmation").GetString()!;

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
        (_, string output, _) = await Run(clock, "grant", "review", "--root", harness.Root.Path, "--expires-days", "7", "--source", a);
        string confirmation = JsonSerializer.Deserialize<JsonElement>(output).GetProperty("confirmation").GetString()!;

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
