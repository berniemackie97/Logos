using System.Net;
using System.Net.Http.Headers;
using Xunit;

namespace Praxis.Api.Tests.Integration;

public sealed class UnauthenticatedLimitTests
{
    [Fact]
    public async Task TenFailedCredentialsInAMinuteRefuseEverythingUntilTheWindowPasses()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron launch lime\n"));
        await harness.StartAsync();
        (Guid grantId, string code, string certificate) = await harness.GrantAsync("a.md");
        harness.Pin(certificate);

        for (int attempt = 0; attempt < 10; attempt++)
        {
            await ComponentHarness.Refusal(await harness.Post("/v1/pair", new { code = "not-the-code" }), HttpStatusCode.Unauthorized);
        }

        // Even the right code is refused while the limit holds, and refusals leave no trace in the accounting.
        for (int attempt = 0; attempt < 20; attempt++)
        {
            await ComponentHarness.Refusal(await harness.Post("/v1/pair", new { code }), HttpStatusCode.TooManyRequests);
        }

        harness.Clock.Now += TimeSpan.FromSeconds(61);
        (_, _, string token) = await harness.PairWithAsync(grantId, code, certificate);
        Assert.Equal(HttpStatusCode.OK, (await harness.Get("/v1/authorization", token)).StatusCode);
    }

    [Fact]
    public async Task RateLimitRefusalsDoNotRaiseTheConcurrentBound()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron launch lime\n"));
        await harness.StartAsync();
        (_, _, string certificate) = await harness.GrantAsync("a.md");
        harness.Pin(certificate);

        for (int attempt = 0; attempt < 10; attempt++)
        {
            await ComponentHarness.Refusal(await harness.Post("/v1/pair", new { code = "not-the-code" }), HttpStatusCode.Unauthorized);
        }

        for (int attempt = 0; attempt < 30; attempt++)
        {
            await ComponentHarness.Refusal(await harness.Post("/v1/pair", new { code = "not-the-code" }), HttpStatusCode.TooManyRequests);
        }

        harness.Clock.Now += TimeSpan.FromSeconds(61);

        // Eight requests hold their slots by never finishing their bodies; the ninth must be refused.
        using CancellationTokenSource release = new();
        List<(Task<HttpResponseMessage> Response, Task Started)> held = [];
        for (int index = 0; index < 8; index++)
        {
            HeldContent content = new(release.Token);
            Task<HttpResponseMessage> response = harness.PostContent("/v1/pair", content);
            held.Add((response, content.Started));
        }

        await Task.WhenAll(held.Select(entry => entry.Started));
        HttpStatusCode probe = HttpStatusCode.OK;
        for (int attempt = 0; attempt < 5 && probe != HttpStatusCode.TooManyRequests; attempt++)
        {
            await Task.Delay(100);
            probe = (await harness.Post("/v1/pair", new { code = "not-the-code" })).StatusCode;
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, probe);
        await release.CancelAsync();
        foreach ((Task<HttpResponseMessage> response, _) in held)
        {
            try
            {
                (await response).Dispose();
            }
            catch (HttpRequestException)
            {
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    /// <summary>A request body that sends its first bytes and then waits, holding the server's slot.</summary>
    private sealed class HeldContent : HttpContent
    {
        private readonly CancellationToken release;
        private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal HeldContent(CancellationToken release)
        {
            this.release = release;
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        internal Task Started => started.Task;

        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            await stream.WriteAsync("{\"code\":"u8.ToArray());
            await stream.FlushAsync();
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, release);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
