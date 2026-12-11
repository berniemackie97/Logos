namespace Praxis.Api.Integration;

/// <summary>
/// Bounds the credential-less endpoints (pairing and renewal): a fixed number of requests in flight at
/// once and a fixed number of failed credentials per minute. A request that is refused never holds a
/// slot, so refusals cannot change how many concurrent requests are admitted later.
/// </summary>
internal sealed class UnauthenticatedLimiter(TimeProvider clock)
{
    internal const int Concurrent = 8;
    internal const int FailedCredentialsPerMinute = 10;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Queue<DateTimeOffset> failures = new();
    private readonly Lock gate = new();
    private int inFlight;

    /// <summary>Takes a slot, or returns false without taking one. Every true result needs one <see cref="Leave"/>.</summary>
    internal bool TryEnter()
    {
        lock (gate)
        {
            DateTimeOffset now = clock.GetUtcNow();
            while (failures.TryPeek(out DateTimeOffset oldest) && now - oldest > Window)
            {
                failures.Dequeue();
            }

            if (failures.Count >= FailedCredentialsPerMinute || inFlight >= Concurrent)
            {
                return false;
            }

            inFlight++;
            return true;
        }
    }

    internal void Leave()
    {
        lock (gate)
        {
            inFlight--;
        }
    }

    internal void RecordFailure()
    {
        lock (gate)
        {
            failures.Enqueue(clock.GetUtcNow());
        }
    }

    internal int InFlight
    {
        get
        {
            lock (gate)
            {
                return inFlight;
            }
        }
    }
}
