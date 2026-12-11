using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Praxis.Api.Tests.Integration;

public sealed class ComponentListenerTests
{
    private const string Launch = "café €5 \U0001F680 launch notes.\r\nrepeat me.\r\nrepeat me.\r\n";

    [Fact]
    public async Task PairedComponentSearchesAndOpensExactBytes()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("launch.md", Launch), ("unrelated.md", "lime only\n"));
        await harness.StartAsync();
        (_, _, string token) = await harness.PairAsync("launch.md", "unrelated.md");

        JsonElement found = await ComponentHarness.Body(await harness.Post("/v1/knowledge/search", new { query = "repeat", limit = 20 }, token));
        JsonElement hit = found.GetProperty("hits").EnumerateArray().Single();
        Assert.Equal("launch.md", hit.GetProperty("title").GetString());
        JsonElement citation = hit.GetProperty("citation");
        JsonElement known = harness.Sources["launch.md"];
        foreach (string key in new[] { "sourceId", "itemId", "sourceDigest", "textDigest" })
        {
            Assert.Equal(known.GetProperty(key).GetString(), citation.GetProperty(key).GetString());
        }

        Assert.Equal(1, citation.GetProperty("revisionId").GetInt32());
        JsonElement opened = await ComponentHarness.Body(await harness.Post("/v1/knowledge/open", new { citation }, token));
        Assert.Equal(found.GetProperty("authorizationRevision").GetString(), opened.GetProperty("authorizationRevision").GetString());
        byte[] text = Encoding.UTF8.GetBytes(opened.GetProperty("text").GetString()!);
        int start = citation.GetProperty("locator").GetProperty("byteOffset").GetInt32() - opened.GetProperty("textByteOffset").GetInt32();
        byte[] excerpt = Encoding.UTF8.GetBytes(hit.GetProperty("excerpt").GetString()!);
        Assert.Equal(citation.GetProperty("locator").GetProperty("byteLength").GetInt32(), excerpt.Length);
        Assert.Equal(excerpt, text[start..(start + excerpt.Length)]);
        Assert.Contains("repeat me.", hit.GetProperty("excerpt").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MultibyteTextAndRepeatedPassagesGetDistinctExactRanges()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("launch.md", Launch));
        await harness.StartAsync();
        (_, _, string token) = await harness.PairAsync("launch.md");

        foreach (string query in new[] { "café", "cafe", "launch", "€5" })
        {
            JsonElement hit = (await ComponentHarness.Body(await harness.Post("/v1/knowledge/search", new { query, limit = 5 }, token)))
                .GetProperty("hits").EnumerateArray().Single();
            JsonElement opened = await ComponentHarness.Body(await harness.Post("/v1/knowledge/open", new { citation = hit.GetProperty("citation") }, token));
            byte[] window = Encoding.UTF8.GetBytes(opened.GetProperty("text").GetString()!);
            byte[] stored = Encoding.UTF8.GetBytes(Launch);
            int offset = hit.GetProperty("citation").GetProperty("locator").GetProperty("byteOffset").GetInt32();
            int length = hit.GetProperty("citation").GetProperty("locator").GetProperty("byteLength").GetInt32();
            Assert.Equal(stored[offset..(offset + length)], Encoding.UTF8.GetBytes(hit.GetProperty("excerpt").GetString()!));
            Assert.Equal(stored[offset..(offset + length)], window[(offset - opened.GetProperty("textByteOffset").GetInt32())..][..length]);
        }
    }

    [Fact]
    public async Task QueriesMatchTextOnlyAndFollowTheAgreedBounds()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("zebrapath.md", "nothing related here\n"));
        await harness.StartAsync();
        (_, _, string token) = await harness.PairAsync("zebrapath.md");
        async Task<HttpResponseMessage> Search(string query) =>
            await harness.Post("/v1/knowledge/search", new { query, limit = 20 }, token);

        // A file name is not text: it neither produces a hit nor reveals itself.
        Assert.Empty((await ComponentHarness.Body(await Search("zebrapath"))).GetProperty("hits").EnumerateArray());
        Assert.Single((await ComponentHarness.Body(await Search("related"))).GetProperty("hits").EnumerateArray());
        Assert.Empty((await ComponentHarness.Body(await Search("???"))).GetProperty("hits").EnumerateArray());
        Assert.Equal("invalid_request,Invalid request,400,invalid_request".Split(',')[0],
            JsonSerializer.Deserialize<JsonElement>(await (await Search(string.Join(' ', Enumerable.Range(0, 17).Select(i => "term" + i)))).Content.ReadAsStringAsync()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Search(new string('a', 65))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Search(new string('a', 64))).StatusCode);
        // 256 code points are allowed even though they take 512 UTF-16 units.
        Assert.Equal(HttpStatusCode.OK, (await Search(string.Concat(Enumerable.Repeat("\U0001F680", 256)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Search(string.Concat(Enumerable.Repeat("\U0001F680", 257)))).StatusCode);
    }

    [Fact]
    public async Task HostOriginAndContractAreCheckedBeforeAnyCredential()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "alpha\n"));
        await harness.StartAsync();
        await harness.PairAsync("a.md");

        Assert.Equal(HttpStatusCode.Forbidden, (await harness.Get("/v1/authorization", "A", r => r.Headers.Host = "localhost")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await harness.Get("/v1/authorization", "A", r => r.Headers.Add("Origin", "http://127.0.0.1"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await harness.Get("/v1/authorization", "A", r => r.Headers.Remove("X-Praxis-Contract"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await harness.Get("/v1/authorization", "A", r => { r.Headers.Remove("X-Praxis-Contract"); r.Headers.Add("X-Praxis-Contract", "knowledge/1.1"); })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await harness.Get("/v1/authorization")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await harness.Get("/v1/authorization", new string('A', 43))).StatusCode);
        Assert.Equal("no-store", (await harness.Get("/v1/authorization")).Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task ClientThatPinsADifferentCertificateRefusesTheServer()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "alpha\n"));
        await using ComponentHarness other = await ComponentHarness.CreateAsync(("a.md", "alpha\n"));
        await harness.StartAsync();
        (_, string code, _) = await harness.GrantAsync("a.md");
        await other.StartAsync();
        (_, _, string foreign) = await other.GrantAsync("a.md");
        harness.Pin(foreign);

        await Assert.ThrowsAsync<HttpRequestException>(() => harness.Post("/v1/pair", new { code }));
    }

    [Fact]
    public async Task OnlyOneOfTwoConcurrentPairingsWinsAndTheCodeIsSingleUse()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "alpha\n"));
        await harness.StartAsync();
        (_, string code, string certificate) = await harness.GrantAsync("a.md");
        harness.Pin(certificate);

        HttpResponseMessage[] attempts = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => harness.Post("/v1/pair", new { code })));

        Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.OK);
        string refusal = await ComponentHarness.Refusal(await harness.Post("/v1/pair", new { code }), HttpStatusCode.Unauthorized);
        Assert.Equal(refusal, await ComponentHarness.Refusal(await harness.Post("/v1/pair", new { code = new string('A', 43) }), HttpStatusCode.Unauthorized));
    }

    [Fact]
    public async Task ExpiredAccessTokenAndGrantAreRefused()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "alpha\n"));
        await harness.StartAsync();
        (_, _, string token) = await harness.PairAsync("a.md");
        Assert.Equal(HttpStatusCode.OK, (await harness.Get("/v1/authorization", token)).StatusCode);

        harness.Clock.Now = harness.Clock.Now.AddMinutes(16);
        Assert.Equal(HttpStatusCode.Unauthorized, (await harness.Get("/v1/authorization", token)).StatusCode);
    }

    [Fact]
    public async Task ARepeatedRenewalSecretRevokesTheWholeFamily()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "alpha\n"));
        await harness.StartAsync();
        (Guid grantId, string renewal, string token) = await harness.PairAsync("a.md");
        (string next, string nextRenewal) = await harness.RenewAsync(grantId, renewal);
        Assert.Equal(HttpStatusCode.OK, (await harness.Get("/v1/authorization", next)).StatusCode);

        HttpResponseMessage replay = await harness.Post("/v1/token", new { grantId = grantId.ToString("D"), renewalSecret = renewal });
        await ComponentHarness.Refusal(replay, HttpStatusCode.Unauthorized);

        await ComponentHarness.Refusal(await harness.Post("/v1/token", new { grantId = grantId.ToString("D"), renewalSecret = nextRenewal }), HttpStatusCode.Unauthorized);
        Assert.Equal(HttpStatusCode.Unauthorized, (await harness.Get("/v1/authorization", next)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await harness.Get("/v1/authorization", token)).StatusCode);
    }

    [Fact]
    public async Task AnExpiredPairingCodeLooksLikeAnyOtherFailure()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "alpha\n"));
        await harness.StartAsync();
        (_, string code, string certificate) = await harness.GrantAsync("a.md");
        harness.Pin(certificate);

        harness.Clock.Now = harness.Clock.Now.AddMinutes(5).AddSeconds(1);
        string expired = await ComponentHarness.Refusal(await harness.Post("/v1/pair", new { code }), HttpStatusCode.Unauthorized);

        Assert.Equal(expired, await ComponentHarness.Refusal(await harness.Post("/v1/pair", new { code = new string('A', 43) }), HttpStatusCode.Unauthorized));
    }

    [Fact]
    public async Task AnExpiredGrantIsRefusedEvenWithAValidRenewalSecret()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "alpha\n"));
        await harness.StartAsync();
        (Guid grantId, string renewal, string token) = await harness.PairAsync("a.md");

        harness.Clock.Now = harness.Clock.Now.AddDays(1).AddMinutes(1);

        await ComponentHarness.Refusal(await harness.Get("/v1/authorization", token), HttpStatusCode.Unauthorized);
        await ComponentHarness.Refusal(await harness.Post("/v1/token", new { grantId = grantId.ToString("D"), renewalSecret = renewal }), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task OnlyTheNumericLoopbackAddressIsServed()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "alpha\n"));
        await harness.StartAsync();

        Assert.Equal("127.0.0.1", harness.Discovery!.Address);
        using System.Net.Sockets.TcpClient reachable = new();
        await reachable.ConnectAsync(System.Net.IPAddress.Loopback, harness.Discovery.Port);

        // The rest of the loopback range, and every other interface, is not bound.
        using System.Net.Sockets.TcpClient other = new();
        await Assert.ThrowsAnyAsync<System.Net.Sockets.SocketException>(
            () => other.ConnectAsync(System.Net.IPAddress.Parse("127.0.0.2"), harness.Discovery.Port));
    }
}

