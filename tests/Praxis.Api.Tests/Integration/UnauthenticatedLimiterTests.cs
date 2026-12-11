using Praxis.Api.Integration;
using Xunit;

namespace Praxis.Api.Tests.Integration;

public sealed class UnauthenticatedLimiterTests
{
    [Fact]
    public void Concurrent_slots_are_bounded_and_returned()
    {
        ManualClock clock = new(DateTimeOffset.UtcNow);
        UnauthenticatedLimiter limiter = new(clock);

        for (int index = 0; index < UnauthenticatedLimiter.Concurrent; index++)
        {
            Assert.True(limiter.TryEnter());
        }

        Assert.False(limiter.TryEnter());
        Assert.Equal(UnauthenticatedLimiter.Concurrent, limiter.InFlight);

        limiter.Leave();
        Assert.True(limiter.TryEnter());
        Assert.False(limiter.TryEnter());
    }

    [Fact]
    public void Rate_limit_rejections_do_not_change_the_concurrent_bound()
    {
        ManualClock clock = new(DateTimeOffset.UtcNow);
        UnauthenticatedLimiter limiter = new(clock);
        for (int index = 0; index < UnauthenticatedLimiter.FailedCredentialsPerMinute; index++)
        {
            Assert.True(limiter.TryEnter());
            limiter.RecordFailure();
            limiter.Leave();
        }

        // Refused requests never held a slot, however many arrive.
        for (int index = 0; index < 50; index++)
        {
            Assert.False(limiter.TryEnter());
        }

        Assert.Equal(0, limiter.InFlight);

        clock.Now += TimeSpan.FromSeconds(61);
        for (int index = 0; index < UnauthenticatedLimiter.Concurrent; index++)
        {
            Assert.True(limiter.TryEnter());
        }

        Assert.False(limiter.TryEnter());
    }

    [Fact]
    public void Failures_stop_counting_once_the_window_has_passed()
    {
        ManualClock clock = new(DateTimeOffset.UtcNow);
        UnauthenticatedLimiter limiter = new(clock);
        for (int index = 0; index < UnauthenticatedLimiter.FailedCredentialsPerMinute; index++)
        {
            Assert.True(limiter.TryEnter());
            limiter.RecordFailure();
            limiter.Leave();
        }

        clock.Now += TimeSpan.FromSeconds(59);
        Assert.False(limiter.TryEnter());
        clock.Now += TimeSpan.FromSeconds(2);
        Assert.True(limiter.TryEnter());
    }

    [Fact]
    public async Task Concurrent_callers_never_exceed_the_bound()
    {
        UnauthenticatedLimiter limiter = new(TimeProvider.System);
        int active = 0;
        int peak = 0;
        Task[] callers = Enumerable.Range(0, 64).Select(_ => Task.Run(async () =>
        {
            for (int round = 0; round < 200; round++)
            {
                if (!limiter.TryEnter())
                {
                    continue;
                }

                int now = Interlocked.Increment(ref active);
                int seen;
                while ((seen = Volatile.Read(ref peak)) < now && Interlocked.CompareExchange(ref peak, now, seen) != seen)
                {
                }

                await Task.Yield();
                Interlocked.Decrement(ref active);
                limiter.Leave();
            }
        })).ToArray();
        await Task.WhenAll(callers);

        Assert.InRange(peak, 1, UnauthenticatedLimiter.Concurrent);
        Assert.Equal(0, limiter.InFlight);
    }
}
