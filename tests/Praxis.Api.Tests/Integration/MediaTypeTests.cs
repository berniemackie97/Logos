using System.Net;
using Xunit;

namespace Praxis.Api.Tests.Integration;

/// <summary>The media types clients must accept, pinned so a change is a deliberate wire decision.</summary>
public sealed class MediaTypeTests
{
    [Fact]
    public async Task SuccessIsJsonAndEveryRefusalIsProblemJson()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron launch\n"));
        await harness.StartAsync();
        (_, _, string token) = await harness.PairAsync("a.md");

        HttpResponseMessage ok = await harness.Get("/v1/authorization", token);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("application/json; charset=utf-8", ok.Content.Headers.ContentType!.ToString());
        Assert.Equal("no-store", ok.Headers.CacheControl!.ToString());

        foreach (HttpResponseMessage refusal in new[]
        {
            await harness.Get("/v1/authorization", "not-a-token"),
            await harness.Get("/v1/nothing-here", token),
            await harness.Post("/v1/knowledge/search", new { query = "", limit = 5 }, token)
        })
        {
            Assert.False(refusal.IsSuccessStatusCode);
            Assert.Equal("application/problem+json", refusal.Content.Headers.ContentType!.ToString());
            Assert.Equal("no-store", refusal.Headers.CacheControl!.ToString());
        }
    }
}
