using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Praxis.Api.Tests.Integration;

public sealed class CitationCorrectnessTests
{
    [Fact]
    public async Task ARangeThatLeavesTheTextOrSplitsACharacterIsNotFoundWhateverTheOtherFieldsSay()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "é heron\n"));
        await harness.StartAsync();
        (_, _, string token) = await harness.PairAsync("a.md");
        Dictionary<string, JsonElement> real = Citation(await Search(harness, token));
        int length = Encoding.UTF8.GetByteCount("é heron\n");

        foreach ((int offset, int span) in new[] { (length, 1), (length - 1, 2), (0, length + 1), (1, 1), (0, 1), (1_048_575, 4096), (0, 4096) })
        {
            HttpResponseMessage response = await Open(harness, token, real, offset, span);
            bool inside = offset + span <= length && offset >= 0 && offset != 1 && !(offset == 0 && span == 1);
            Assert.Equal(inside ? HttpStatusCode.OK : HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task AnEditedSourceMakesTheOldCitationNotFoundAndTheNewDigestsExact()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron one\n"));
        await harness.StartAsync();
        (_, _, string token) = await harness.PairAsync("a.md");
        JsonElement first = await Search(harness, token);
        string firstRevision = first.GetProperty("authorizationRevision").GetString()!;
        Dictionary<string, JsonElement> old = Citation(first);
        Assert.Equal(Hex("heron one\n"), old["textDigest"].GetString());

        await harness.StopAsync();
        await harness.Verb("edit", new { root = harness.Root.Path, sourceId = harness.SourceId("a.md").ToString("D"), append = "heron two\n" });
        await harness.StartAsync();

        await ComponentHarness.Refusal(await Open(harness, token, old, 0, 4), HttpStatusCode.NotFound);
        JsonElement second = await Search(harness, token);
        Dictionary<string, JsonElement> current = Citation(second);
        Assert.NotEqual(firstRevision, second.GetProperty("authorizationRevision").GetString());
        Assert.Equal(2, current["revisionId"].GetInt32());
        Assert.Equal(Hex("heron one\nheron two\n"), current["textDigest"].GetString());
        Assert.NotEqual(old["sourceDigest"].GetString(), current["sourceDigest"].GetString());
        Assert.Equal(HttpStatusCode.OK, (await Open(harness, token, current, 0, 5)).StatusCode);
    }

    [Fact]
    public async Task ChangesToHiddenSourcesNeverChangeTheRevisionOrTheCitations()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("shown.md", "heron shown\n"), ("hidden.md", "heron hidden\n"));
        (Guid grantId, string code, string certificate) = await harness.GrantAsync("shown.md");
        await harness.StartAsync();
        (_, _, string token) = await harness.PairWithAsync(grantId, code, certificate);
        string before = (await Search(harness, token)).ToString();

        await harness.StopAsync();
        string hidden = harness.SourceId("hidden.md").ToString("D");
        await harness.Verb("edit", new { root = harness.Root.Path, sourceId = hidden, append = "heron more hidden\n" });
        await harness.Verb("rename", new { root = harness.Root.Path, sourceId = hidden, suffix = "-x" });
        await harness.Verb("deny", new { root = harness.Root.Path, sourceId = hidden });
        await harness.Verb("revoke", new { root = harness.Root.Path, sourceId = hidden });
        await harness.StartAsync();

        Assert.Equal(before, (await Search(harness, token)).ToString());
    }

    private static async Task<JsonElement> Search(ComponentHarness harness, string token) =>
        await ComponentHarness.Body(await harness.Post("/v1/knowledge/search", new { query = "heron", limit = 20 }, token));

    private static Dictionary<string, JsonElement> Citation(JsonElement search) =>
        search.GetProperty("hits")[0].GetProperty("citation").EnumerateObject().ToDictionary(property => property.Name, property => property.Value);

    private static Task<HttpResponseMessage> Open(ComponentHarness harness, string token, Dictionary<string, JsonElement> citation, int offset, int length)
    {
        Dictionary<string, object> changed = citation.ToDictionary(pair => pair.Key, pair => (object)pair.Value);
        changed["locator"] = new { byteOffset = offset, byteLength = length };
        return harness.Post("/v1/knowledge/open", new { citation = changed }, token);
    }

    private static string Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
