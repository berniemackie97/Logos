using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace Praxis.Api.Tests.Integration;

/// <summary>
/// A measurement, not a gate: 100 synthetic documents at the extraction size limit. It runs only when
/// PRAXIS_MEASURE_RETRIEVAL is set, because building the corpus takes about a minute.
/// </summary>
public sealed class RetrievalMeasurementTests(ITestOutputHelper output)
{
    [Fact]
    public async Task HundredDocumentsAtTheExtractionLimit()
    {
        if (Environment.GetEnvironmentVariable("PRAXIS_MEASURE_RETRIEVAL") is null)
        {
            return;
        }

        const int documents = 100;
        string[] names = [.. Enumerable.Range(0, documents).Select(index => $"doc{index:D3}.md")];
        await using ComponentHarness harness = await ComponentHarness.CreateAsync();
        harness.ClientTimeout = TimeSpan.FromMinutes(5);
        foreach ((string name, int index) in names.Select((name, index) => (name, index)))
        {
            await harness.AddAsync(name, Document(index));
        }

        await harness.StartAsync();
        (_, _, string token) = await harness.PairAsync(names);
        GC.Collect();
        long before = GC.GetTotalMemory(true);
        long peak = before;

        async Task<(double Milliseconds, JsonElement Body)> Time(Func<Task<HttpResponseMessage>> request)
        {
            Stopwatch watch = Stopwatch.StartNew();
            JsonElement body = await ComponentHarness.Body(await request());
            watch.Stop();
            output.WriteLine($"  request took {watch.Elapsed.TotalMilliseconds:F0} ms");
            peak = Math.Max(peak, GC.GetTotalMemory(false));
            return (watch.Elapsed.TotalMilliseconds, body);
        }

        List<double> polls = [];
        for (int round = 0; round < 5; round++)
        {
            polls.Add((await Time(() => harness.Get("/v1/authorization", token))).Milliseconds);
        }

        List<double> searches = [];
        JsonElement hits = default;
        foreach (string query in new[] { "marker", "heron lime", "zzzzunmatched", "shared" })
        {
            Stopwatch watch = Stopwatch.StartNew();
            HttpResponseMessage raw = await harness.Post("/v1/knowledge/search", new { query, limit = 20 }, token);
            output.WriteLine($"  search '{query}': {(int)raw.StatusCode} after {watch.Elapsed.TotalMilliseconds:F0} ms");
            if (!raw.IsSuccessStatusCode)
            {
                continue;
            }

            (double milliseconds, JsonElement body) = await Time(() => harness.Post("/v1/knowledge/search", new { query, limit = 20 }, token));
            searches.Add(milliseconds);
            if (query == "heron lime")
            {
                hits = body;
            }
        }

        JsonElement citation = hits.GetProperty("hits")[0].GetProperty("citation");
        List<double> opens = [];
        for (int round = 0; round < 5; round++)
        {
            opens.Add((await Time(() => harness.Post("/v1/knowledge/open", new { citation }, token))).Milliseconds);
        }

        output.WriteLine($"documents={documents} bytes each≈{Encoding.UTF8.GetByteCount(Document(0))}");
        output.WriteLine($"authorization poll ms: {string.Join(", ", polls.Select(value => value.ToString("F0")))}");
        output.WriteLine($"search ms (marker, heron lime, unmatched, shared): {string.Join(", ", searches.Select(value => value.ToString("F0")))}");
        output.WriteLine($"open ms: {string.Join(", ", opens.Select(value => value.ToString("F0")))}");
        output.WriteLine($"managed heap before={before / 1048576} MiB peak={peak / 1048576} MiB working set={Environment.WorkingSet / 1048576} MiB");
        Assert.True(polls.Max() < 30_000 && searches.Max() < 30_000 && opens.Max() < 30_000, "a request approached the 30-second deadline");
    }

    private static string Document(int index)
    {
        StringBuilder text = new(1024 * 1024);
        text.Append($"unique{index:D3}word heron lime shared\n");
        for (int line = 0; text.Length < 1024 * 1024 - 200; line++)
        {
            text.Append("marker ").Append(index).Append(' ').Append(line).Append(" alpha beta gamma delta epsilon zeta eta theta iota kappa\n");
        }

        return text.ToString();
    }
}
