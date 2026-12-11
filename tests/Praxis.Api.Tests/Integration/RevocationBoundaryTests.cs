using System.Net;
using Xunit;

namespace Praxis.Api.Tests.Integration;

/// <summary>
/// What is and is not promised. The grant is read again after the work and before the response is
/// released: a revocation, scope change or expiry committed before that read stops the response. One
/// committed after it can still be followed by the response already being written; the next request is
/// refused, and the client clears what it holds when the next authorization poll says so.
/// </summary>
public sealed class RevocationBoundaryTests
{
    private const string Heron = "heron launch lime\n";

    [Fact]
    public async Task RevocationBetweenTheWorkAndTheFinalCheckStopsTheResponse()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", Heron));
        Guid grantId = Guid.Empty;
        bool armed = false;
        await harness.StartAsync(beforeResponse: () =>
        {
            if (armed)
            {
                Assert.True(harness.Root.OpenGrants(harness.Clock).Revoke(grantId));
            }
        });
        (grantId, _, string token) = await harness.PairAsync("a.md");

        armed = true;
        await ComponentHarness.Refusal(await harness.Post("/v1/knowledge/search", new { query = "heron", limit = 5 }, token), HttpStatusCode.Unauthorized);
        await ComponentHarness.Refusal(await harness.Get("/v1/authorization", token), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ScopeRemovalBetweenTheWorkAndTheFinalCheckStopsTheResponseForEveryOperation()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", Heron), ("b.md", Heron));
        Guid grantId = Guid.Empty;
        Guid removed = harness.SourceId("a.md");
        bool armed = false;
        await harness.StartAsync(beforeResponse: () =>
        {
            if (armed)
            {
                armed = false;
                Assert.True(harness.Root.OpenGrants(harness.Clock).RemoveSource(grantId, removed));
            }
        });
        (grantId, _, string token) = await harness.PairAsync("a.md", "b.md");
        System.Text.Json.JsonElement hit = (await ComponentHarness.Body(await harness.Post("/v1/knowledge/search",
            new { query = "heron", limit = 5, sourceIds = new[] { removed.ToString("D") } }, token))).GetProperty("hits")[0].GetProperty("citation");

        armed = true;
        await ComponentHarness.Refusal(await harness.Post("/v1/knowledge/open", new { citation = hit }, token), HttpStatusCode.ServiceUnavailable);

        // The next request sees the reduced scope: the removed source is gone, as if it never existed.
        await ComponentHarness.Refusal(await harness.Post("/v1/knowledge/open", new { citation = hit }, token), HttpStatusCode.NotFound);
        Assert.Single((await ComponentHarness.Body(await harness.Post("/v1/knowledge/search", new { query = "heron", limit = 5 }, token)))
            .GetProperty("hits").EnumerateArray());
    }

    [Fact]
    public async Task ExpiryBetweenTheWorkAndTheFinalCheckStopsTheResponse()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", Heron));
        bool armed = false;
        await harness.StartAsync(beforeResponse: () =>
        {
            if (armed)
            {
                harness.Clock.Now += TimeSpan.FromDays(400);
            }
        });
        (_, _, string token) = await harness.PairAsync("a.md");

        armed = true;
        await ComponentHarness.Refusal(await harness.Get("/v1/authorization", token), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task EveryRequestStartedAfterARevocationIsRefusedUnderLoad()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", Heron));
        await harness.StartAsync();
        (Guid grantId, _, string token) = await harness.PairAsync("a.md");

        long revokedAt = long.MaxValue;
        using CancellationTokenSource stop = new();
        List<(long Started, HttpStatusCode Status)> observed = [];
        Task[] callers = [.. Enumerable.Range(0, 6).Select(_ => Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                HttpResponseMessage response = await harness.Get("/v1/authorization", token);
                lock (observed)
                {
                    observed.Add((started, response.StatusCode));
                }
            }
        }))];

        await Task.Delay(300);
        Assert.True(harness.Root.OpenGrants(harness.Clock).Revoke(grantId));
        Volatile.Write(ref revokedAt, System.Diagnostics.Stopwatch.GetTimestamp());
        await Task.Delay(300);
        await stop.CancelAsync();
        await Task.WhenAll(callers);

        Assert.Contains(observed, entry => entry.Status == HttpStatusCode.OK);
        Assert.Contains(observed, entry => entry.Status == HttpStatusCode.Unauthorized);
        Assert.DoesNotContain(observed, entry => entry.Started > Volatile.Read(ref revokedAt) && entry.Status == HttpStatusCode.OK);
    }
}
