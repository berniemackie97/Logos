using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Xunit;

namespace Praxis.Api.Tests.Integration;

/// <summary>Search work is bounded by the size of the text, never by how often a term repeats, and a deadline reaches into SQLite.</summary>
public sealed class WorkBoundTests
{
    [Fact]
    public async Task ATermRepeatedHundredsOfThousandsOfTimesIsAnsweredQuickly()
    {
        // 'a ' repeated: one token per two bytes, the worst case for highlighting (minutes per document).
        string text = string.Concat(Enumerable.Repeat("a ", 450_000)) + "\n";
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("one.md", text), ("two.md", text), ("three.md", text));
        await harness.StartAsync();
        (_, _, string token) = await harness.PairAsync("one.md", "two.md", "three.md");

        Stopwatch watch = Stopwatch.StartNew();
        JsonElement result = await ComponentHarness.Body(await harness.Post("/v1/knowledge/search", new { query = "a", limit = 20 }, token));
        watch.Stop();

        Assert.Equal(3, result.GetProperty("hits").GetArrayLength());
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task ARunningStatementIsInterruptedWhenTheDeadlinePasses()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron\n"));
        using Praxis.Infrastructure.Persistence.SqliteCatalog catalog = harness.Root.OpenCatalog(harness.Clock);
        using CancellationTokenSource deadline = new(TimeSpan.FromMilliseconds(300));
        Stopwatch watch = Stopwatch.StartNew();

        await Assert.ThrowsAsync<OperationCanceledException>(() => Task.Run(() => catalog.Scoped.WithView(new HashSet<Guid> { harness.SourceId("a.md") }, view =>
        {
            using Microsoft.Data.Sqlite.SqliteCommand forever = view.Connection.CreateCommand();
            forever.CommandText = "WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c) SELECT count(*) FROM c";
            return forever.ExecuteScalar();
        }, deadline.Token)));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"cancellation took {watch.Elapsed}");
    }

    [Fact]
    public async Task ASlowSearchDoesNotHoldUpAuthorizationPollsOrGrantAdministration()
    {
        string text = string.Concat(Enumerable.Repeat("marker alpha beta gamma delta\n", 20_000));
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(Enumerable.Range(0, 12).Select(index => ($"d{index}.md", text)).ToArray());
        await harness.StartAsync();
        (Guid grantId, _, string token) = await harness.PairAsync(harness.Sources.Keys.ToArray());

        using CancellationTokenSource stop = new();
        Task[] searches = [.. Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                (await harness.Post("/v1/knowledge/search", new { query = "marker alpha", limit = 20 }, token)).Dispose();
            }
        }))];

        List<double> polls = [];
        List<double> administration = [];
        for (int round = 0; round < 8; round++)
        {
            Stopwatch watch = Stopwatch.StartNew();
            Assert.Equal(HttpStatusCode.OK, (await harness.Get("/v1/authorization", token)).StatusCode);
            polls.Add(watch.Elapsed.TotalMilliseconds);
            watch.Restart();
            Assert.NotEmpty(harness.Root.OpenGrants(harness.Clock).List());
            administration.Add(watch.Elapsed.TotalMilliseconds);
        }

        await stop.CancelAsync();
        await Task.WhenAll(searches);
        _ = grantId;

        // Polls and administration are never queued behind a search: each takes a small multiple of its quiet time.
        Assert.True(polls.Max() < 5_000, $"a poll took {polls.Max():F0} ms");
        Assert.True(administration.Max() < 2_000, $"grant administration took {administration.Max():F0} ms");
    }
}
