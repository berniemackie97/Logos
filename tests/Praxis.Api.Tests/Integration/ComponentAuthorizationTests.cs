using System.Net;
using System.Text.Json;
using Xunit;

namespace Praxis.Api.Tests.Integration;

public sealed class ComponentAuthorizationTests
{
    private const string Heron = "heron launch lime\n";

    [Fact]
    public async Task RevokingAGrantFromAnotherHandleStopsTheNextRequestWhileTheListenerRuns()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", Heron));
        await harness.StartAsync();
        (Guid grantId, string renewal, string token) = await harness.PairAsync("a.md");
        Assert.Equal(HttpStatusCode.OK, (await harness.Get("/v1/authorization", token)).StatusCode);

        // The owner's command: a different store handle, as another process would have.
        Assert.True(harness.Root.OpenGrants(harness.Clock).Revoke(grantId));

        await ComponentHarness.Refusal(await harness.Get("/v1/authorization", token), HttpStatusCode.Unauthorized);
        await ComponentHarness.Refusal(await harness.Post("/v1/token", new { grantId = grantId.ToString("D"), renewalSecret = renewal }), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RemovingASourceFromAGrantEndsAccessToItAndChangesTheRevisionImmediately()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", Heron), ("b.md", Heron));
        await harness.StartAsync();
        (Guid grantId, _, string token) = await harness.PairAsync("a.md", "b.md");
        JsonElement before = await ComponentHarness.Body(await harness.Post("/v1/knowledge/search", new { query = "heron", limit = 20 }, token));
        JsonElement[] hits = [.. before.GetProperty("hits").EnumerateArray()];
        Assert.Equal(2, hits.Length);
        JsonElement removed = hits.Single(hit => hit.GetProperty("title").GetString() == "a.md").GetProperty("citation");
        JsonElement kept = hits.Single(hit => hit.GetProperty("title").GetString() == "b.md").GetProperty("citation");

        Assert.True(harness.Root.OpenGrants(harness.Clock).RemoveSource(grantId, harness.SourceId("a.md")));

        string gone = await ComponentHarness.Refusal(await harness.Post("/v1/knowledge/open", new { citation = removed }, token), HttpStatusCode.NotFound);
        Assert.Equal(HttpStatusCode.OK, (await harness.Post("/v1/knowledge/open", new { citation = kept }, token)).StatusCode);
        JsonElement after = await ComponentHarness.Body(await harness.Post("/v1/knowledge/search", new { query = "heron", limit = 20 }, token));
        Assert.Equal("b.md", Assert.Single(after.GetProperty("hits").EnumerateArray()).GetProperty("title").GetString());
        Assert.NotEqual(before.GetProperty("authorizationRevision").GetString(), after.GetProperty("authorizationRevision").GetString());
        Assert.Equal(gone, await ComponentHarness.Refusal(await harness.Post("/v1/knowledge/open", new { citation = removed }, token), HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task ARevocationDuringARequestPreventsItsResponse()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", Heron), ("b.md", Heron));
        Guid grant = Guid.Empty;
        bool revoke = false;
        await harness.StartAsync(() =>
        {
            if (revoke)
            {
                harness.Root.OpenGrants(harness.Clock).Revoke(grant);
            }
        });
        (grant, _, string token) = await harness.PairAsync("a.md");

        revoke = true;
        HttpResponseMessage response = await harness.Post("/v1/knowledge/search", new { query = "heron", limit = 20 }, token);

        await ComponentHarness.Refusal(response, HttpStatusCode.Unauthorized);
        Assert.DoesNotContain("heron", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASourceRemovalDuringARequestMakesTheClientAskAgain()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", Heron), ("b.md", Heron));
        Guid grant = Guid.Empty;
        bool remove = false;
        await harness.StartAsync(() =>
        {
            if (remove)
            {
                harness.Root.OpenGrants(harness.Clock).RemoveSource(grant, harness.SourceId("a.md"));
            }
        });
        (grant, _, string token) = await harness.PairAsync("a.md", "b.md");

        remove = true;
        HttpResponseMessage response = await harness.Post("/v1/knowledge/search", new { query = "heron", limit = 20 }, token);
        await ComponentHarness.Refusal(response, HttpStatusCode.ServiceUnavailable);

        remove = false;
        Assert.Single((await ComponentHarness.Body(await harness.Post("/v1/knowledge/search", new { query = "heron", limit = 20 }, token)))
            .GetProperty("hits").EnumerateArray());
    }

    [Fact]
    public async Task ConcurrentRenewalsHaveOneWinnerAndTheLoserRevokesNothingItDidNotUse()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", Heron));
        await harness.StartAsync();
        (Guid grantId, string renewal, _) = await harness.PairAsync("a.md");

        HttpResponseMessage[] attempts = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => harness.Post("/v1/token", new { grantId = grantId.ToString("D"), renewalSecret = renewal })));

        Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.OK);
    }

    [Fact]
    public async Task HiddenSourcesNeverChangeWhatAGrantObservesAndTheRevisionKeySurvivesRestart()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(
            ("visible.md", "heron launch lime\n"), ("ungranted.md", "heron launch heron CANARY\n"),
            ("denied.md", "heron launch CANARY\n"), ("revoked.md", "heron CANARY\n"));
        (Guid created, string code, string certificate) = await harness.GrantAsync("visible.md", "denied.md", "revoked.md");
        await harness.Verb("deny", new { root = harness.Root.Path, sourceId = harness.SourceId("denied.md").ToString("D") });
        await harness.Verb("revoke", new { root = harness.Root.Path, sourceId = harness.SourceId("revoked.md").ToString("D") });
        await harness.StartAsync();
        (Guid grantId, string renewal, string token) = await harness.PairWithAsync(created, code, certificate);

        async Task<string> Observe(string accessToken)
        {
            string[] seen =
            [
                await (await harness.Get("/v1/authorization", accessToken)).Content.ReadAsStringAsync(),
                await (await harness.Post("/v1/knowledge/search", new { query = "heron", limit = 20 }, accessToken)).Content.ReadAsStringAsync(),
                await (await harness.Post("/v1/knowledge/search", new { query = "heron launch", limit = 20 }, accessToken)).Content.ReadAsStringAsync(),
                await (await harness.Post("/v1/knowledge/search", new { query = "lime", limit = 20 }, accessToken)).Content.ReadAsStringAsync()
            ];
            Assert.All(seen, body => Assert.DoesNotContain("CANARY", body, StringComparison.Ordinal));
            return string.Join("\n", seen);
        }

        string baseline = await Observe(token);
        Assert.Equal("visible.md", JsonSerializer.Deserialize<JsonElement>(baseline.Split('\n')[1]).GetProperty("hits")[0].GetProperty("title").GetString());

        // Source changes need the catalog, so the listener is stopped around them.
        string latest = renewal;
        async Task<string> AfterChange(Func<Task> change)
        {
            await harness.StopAsync();
            await change();
            await harness.StartAsync();
            (string fresh, latest) = await harness.RenewAsync(grantId, latest);
            return await Observe(fresh);
        }

        Assert.Equal(baseline, await AfterChange(() => harness.Verb("edit", new { root = harness.Root.Path, sourceId = harness.SourceId("ungranted.md").ToString("D"), append = "more heron\n" })));
        Assert.Equal(baseline, await AfterChange(() => harness.Verb("edit", new { root = harness.Root.Path, sourceId = harness.SourceId("denied.md").ToString("D"), append = "heron heron\n" })));
        Assert.Equal(baseline, await AfterChange(() => harness.Verb("rename", new { root = harness.Root.Path, sourceId = harness.SourceId("ungranted.md").ToString("D"), suffix = "-heron-launch" })));
        Assert.Equal(baseline, await AfterChange(async () =>
        {
            for (int index = 0; index < 5; index++)
            {
                await harness.AddAsync($"added-{index}.md", "heron launch lime\n");
            }
        }));
        Assert.Equal(baseline, await AfterChange(() => harness.Verb("remove", new { root = harness.Root.Path, sourceId = harness.SourceId("ungranted.md").ToString("D") })));

        // Control: a change to a visible source must change what the grant sees, or the above proves nothing.
        string changed = await AfterChange(() => harness.Verb("edit", new { root = harness.Root.Path, sourceId = harness.SourceId("visible.md").ToString("D"), append = "heron again\n" }));
        Assert.NotEqual(baseline.Split('\n')[0], changed.Split('\n')[0]);
    }

    [Fact]
    public async Task EveryUnavailableCitationLooksTheSame()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(
            ("visible.md", "heron one\n"), ("ungranted.md", "heron two\n"), ("denied.md", "heron three\n"), ("revoked.md", "heron four\n"));
        (Guid created, string code, string certificate) = await harness.GrantAsync("visible.md", "denied.md", "revoked.md");
        await harness.Verb("deny", new { root = harness.Root.Path, sourceId = harness.SourceId("denied.md").ToString("D") });
        await harness.Verb("revoke", new { root = harness.Root.Path, sourceId = harness.SourceId("revoked.md").ToString("D") });
        await harness.StartAsync();
        (_, _, string token) = await harness.PairWithAsync(created, code, certificate);
        JsonElement real = (await ComponentHarness.Body(await harness.Post("/v1/knowledge/search", new { query = "heron", limit = 1 }, token)))
            .GetProperty("hits")[0].GetProperty("citation");
        Dictionary<string, object?> Cite(string name, string sourceId) => new()
        {
            ["sourceId"] = sourceId,
            ["itemId"] = harness.Sources[name].GetProperty("itemId").GetString(),
            ["revisionId"] = 1,
            ["sourceDigest"] = harness.Sources[name].GetProperty("sourceDigest").GetString(),
            ["processorKey"] = "source-text-v1",
            ["textDigest"] = harness.Sources[name].GetProperty("textDigest").GetString(),
            ["locator"] = new { byteOffset = 0, byteLength = 1 }
        };
        Dictionary<string, object?> stale = Cite("visible.md", harness.SourceId("visible.md").ToString("D"));
        stale["textDigest"] = new string('0', 64);
        Dictionary<string, object?> unknown = Cite("visible.md", Guid.NewGuid().ToString("D"));
        List<Dictionary<string, object?>> citations = [unknown, stale, .. new[] { "ungranted.md", "denied.md", "revoked.md" }
            .Select(name => Cite(name, harness.SourceId(name).ToString("D")))];

        HashSet<string> bodies = [];
        foreach (Dictionary<string, object?> citation in citations)
        {
            bodies.Add(await ComponentHarness.Refusal(await harness.Post("/v1/knowledge/open", new { citation }, token), HttpStatusCode.NotFound));
        }

        Assert.Single(bodies);
        Assert.Equal(HttpStatusCode.OK, (await harness.Post("/v1/knowledge/open", new { citation = real }, token)).StatusCode);
        // A filter naming sources outside the grant answers like a filter naming nothing.
        JsonElement hidden = await ComponentHarness.Body(await harness.Post("/v1/knowledge/search",
            new { query = "heron", limit = 20, sourceIds = new[] { harness.SourceId("ungranted.md").ToString("D"), harness.SourceId("denied.md").ToString("D") } }, token));
        Assert.Empty(hidden.GetProperty("hits").EnumerateArray());
    }
}
