using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Praxis.Api.Tests.Integration;

public sealed class ResponseBoundsTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int ResponseLimit = 512 * 1024;

    [Fact]
    public async Task ASlowRequestIsRefusedAndNeverAnswered()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron launch lime\n"));
        bool slow = false;
        await harness.StartAsync(beforeResponse: () =>
        {
            if (slow)
            {
                Thread.Sleep(2_500);
            }
        }, deadline: TimeSpan.FromSeconds(2));
        (_, _, string token) = await harness.PairAsync("a.md");

        slow = true;
        await ComponentHarness.Refusal(await harness.Get("/v1/authorization", token), HttpStatusCode.ServiceUnavailable);

        slow = false;
        Assert.Equal(HttpStatusCode.OK, (await harness.Get("/v1/authorization", token)).StatusCode);
    }

    [Fact]
    public async Task MatchingStopsBetweenDocumentsOnceTheDeadlineHasPassed()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron launch lime\n"), ("b.md", "heron again\n"));
        using Praxis.Infrastructure.Persistence.SqliteCatalog catalog = harness.Root.OpenCatalog(harness.Clock);
        HashSet<Guid> allowed = [harness.SourceId("a.md"), harness.SourceId("b.md")];
        using CancellationTokenSource expired = new();
        await expired.CancelAsync();

        catalog.Scoped.WithView(allowed, view =>
        {
            Assert.Equal(2, view.Match("heron").Count);
            Assert.Throws<OperationCanceledException>(() => view.Match("heron", expired.Token));
            return true;
        });
    }

    [Theory]
    [InlineData("<", 1)] // escaped as six bytes each; control characters never reach stored text
    [InlineData("\U0001F600", 4)] // four bytes of text become a twelve-byte surrogate pair escape
    [InlineData("中", 3)]
    public async Task OpeningTheLargestWindowStaysInsideTheResponseLimitWhateverTheEscaping(string unit, int bytes)
    {
        string text = string.Concat(Enumerable.Repeat(unit, 80 * 1024 / bytes)) + "\nheron\n";
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("big.md", text));
        await harness.StartAsync();
        (_, _, string token) = await harness.PairAsync("big.md");

        JsonElement search = await ComponentHarness.Body(await harness.Post("/v1/knowledge/search", new { query = "heron", limit = 20 }, token));
        JsonElement citation = search.GetProperty("hits")[0].GetProperty("citation");
        HttpResponseMessage response = await harness.Post("/v1/knowledge/open", new { citation }, token);
        byte[] body = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.InRange(body.Length, 1, ResponseLimit);
        JsonElement opened = JsonSerializer.Deserialize<JsonElement>(body);
        Assert.True(Encoding.UTF8.GetByteCount(opened.GetProperty("text").GetString()!) <= 64 * 1024);
    }

    [Fact]
    public void TheLargestValidResponsesAreMeasuredNotAssumed()
    {
        string revision = new('A', 43);
        string title = string.Concat(Enumerable.Repeat("\U0001F600", 255)); // 255 code points, 12 bytes each once escaped
        Praxis.Api.Integration.Wire.Citation citation = new(Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("D"), int.MaxValue,
            new string('f', 64), "source-text-v1", new string('f', 64), new Praxis.Api.Integration.Wire.Locator(1_048_575, 4096));

        int Size(object response) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(response, response.GetType(), Praxis.Api.Integration.Wire.Json).Length;
        Praxis.Api.Integration.Wire.SearchResponse Search(int excerptBytes) => new(revision, [.. Enumerable.Range(0, 20).Select(_ =>
            new Praxis.Api.Integration.Wire.Hit(citation, title, new string('<', excerptBytes)))]);

        int logosSearch = Size(Search(480)); // Logos cites at most 480 bytes
        int logosOpen = Size(new Praxis.Api.Integration.Wire.OpenResponse(revision, title, 1_048_575, new string('<', 64 * 1024)));
        int schemaSearch = Size(Search(4096)); // what the schema alone would allow
        output.WriteLine($"largest Logos search response {logosSearch} bytes; largest open response {logosOpen} bytes; schema-only search maximum {schemaSearch} bytes; bound {ResponseLimit}");

        Assert.InRange(logosSearch, 1, ResponseLimit);
        Assert.InRange(logosOpen, 1, ResponseLimit);
        Assert.True(schemaSearch > ResponseLimit, "the schema alone allows a search response above the bound, so the bound must be enforced, not assumed");
    }

    [Fact]
    public async Task TwentyHitsOfEscapeHeavyExcerptsStayInsideTheResponseLimit()
    {
        (string, string)[] documents = [.. Enumerable.Range(0, 24).Select(index =>
            ($"d{index}.md", string.Concat(Enumerable.Repeat("<", 500)) + " heron " + string.Concat(Enumerable.Repeat("<", 500)) + "\n"))];
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(documents);
        await harness.StartAsync();
        (_, _, string token) = await harness.PairAsync(documents.Select(document => document.Item1).ToArray());

        HttpResponseMessage response = await harness.Post("/v1/knowledge/search", new { query = "heron", limit = 20 }, token);
        byte[] body = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(20, JsonSerializer.Deserialize<JsonElement>(body).GetProperty("hits").GetArrayLength());
        Assert.InRange(body.Length, 1, ResponseLimit);
    }
}
