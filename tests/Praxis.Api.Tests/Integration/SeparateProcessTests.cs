using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Xunit;

namespace Praxis.Api.Tests.Integration;

/// <summary>The listener as its own process, administered from this one: the case the grant store exists for.</summary>
public sealed class SeparateProcessTests
{
    [Fact]
    public async Task GrantsAreCreatedChangedAndRevokedWhileAnotherProcessServes()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(
            ("a.md", "heron launch\n"), ("b.md", "heron lime\n"), ("c.md", "later heron\n"));
        JsonElement started = ComponentHarness.Element(await harness.Verb("start", new { root = harness.Root.Path })).GetProperty("discovery");
        try
        {
            int port = started.GetProperty("port").GetInt32();
            Assert.Equal("127.0.0.1", started.GetProperty("address").GetString());
            Assert.NotEqual(Environment.ProcessId, started.GetProperty("processId").GetInt32());

            // The child holds the catalog, so a source cannot change here, but grants can.
            await Assert.ThrowsAnyAsync<IOException>(() => harness.Verb("add", new { root = harness.Root.Path, file = "x", name = "x.md" }));
            (Guid first, string code, string certificate) = await harness.GrantAsync("a.md", "b.md");
            harness.UseServer(port, certificate);
            JsonElement pair = await ComponentHarness.Body(await harness.Post("/v1/pair", new { code }));
            (string token, string renewal) = await harness.RenewAsync(first, pair.GetProperty("renewalSecret").GetString()!);
            Assert.Equal(2, (await Hits(harness, token)).Length);

            // A second grant, created while the first is in use, does not disturb it.
            (Guid second, string secondCode, _) = await harness.GrantAsync("c.md");
            JsonElement secondPair = await ComponentHarness.Body(await harness.Post("/v1/pair", new { code = secondCode }));
            (string secondToken, _) = await harness.RenewAsync(second, secondPair.GetProperty("renewalSecret").GetString()!);
            Assert.Single(await Hits(harness, secondToken));
            Assert.Equal(2, (await Hits(harness, token)).Length);

            await harness.Verb("ungrant", new { root = harness.Root.Path, grantId = first.ToString("D"), sourceId = harness.SourceId("a.md").ToString("D") });
            Assert.Single(await Hits(harness, token));

            await harness.Verb("revoke-grant", new { root = harness.Root.Path, grantId = first.ToString("D") });
            await ComponentHarness.Refusal(await harness.Get("/v1/authorization", token), HttpStatusCode.Unauthorized);
            await ComponentHarness.Refusal(await harness.Post("/v1/token", new { grantId = first.ToString("D"), renewalSecret = renewal }), HttpStatusCode.Unauthorized);
            Assert.Single(await Hits(harness, secondToken));
        }
        finally
        {
            await harness.Verb("stop", new { root = harness.Root.Path });
        }

        Assert.False(File.Exists(Path.Combine(harness.Root.IntegrationDirectory, "logos.json")));
    }

    [Fact]
    public async Task AStaleDiscoveryRecordIsReplacedAndNeverKillsAnUnrelatedProcess()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron launch\n"));
        string discovery = Path.Combine(harness.Root.IntegrationDirectory, "logos.json");

        // A crash left a record naming a process that is not serving this fixture: this very test process.
        string stale = JsonSerializer.Serialize(new
        {
            address = "127.0.0.1",
            port = 1,
            contracts = new[] { "knowledge/1.0" },
            processId = Environment.ProcessId,
            startedAt = "2020-01-01T00:00:00.0000000Z"
        });
        await File.WriteAllTextAsync(discovery, stale);
        Assert.False(harness.Root.IsServed());

        await harness.Verb("stop", new { root = harness.Root.Path });
        Assert.False(File.Exists(discovery));
        Assert.True(Process.GetCurrentProcess().Responding);

        await File.WriteAllTextAsync(discovery, stale);
        JsonElement started = ComponentHarness.Element(await harness.Verb("start", new { root = harness.Root.Path })).GetProperty("discovery");
        try
        {
            Assert.NotEqual(Environment.ProcessId, started.GetProperty("processId").GetInt32());
            Assert.True(harness.Root.IsServed());

            // A second listener on the same fixture cannot take the catalog, and leaves the first one's record alone.
            await Assert.ThrowsAnyAsync<Exception>(() => harness.Verb("start", new { root = harness.Root.Path }));
            Assert.Equal(started.GetProperty("port").GetInt32(),
                JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(discovery)).GetProperty("port").GetInt32());
        }
        finally
        {
            await harness.Verb("stop", new { root = harness.Root.Path });
        }

        Assert.False(harness.Root.IsServed());
    }

    private static async Task<JsonElement[]> Hits(ComponentHarness harness, string token) =>
        [.. (await ComponentHarness.Body(await harness.Post("/v1/knowledge/search", new { query = "heron", limit = 20 }, token)))
            .GetProperty("hits").EnumerateArray()];
}
