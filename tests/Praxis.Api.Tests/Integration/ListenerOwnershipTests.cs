using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace Praxis.Api.Tests.Integration;

/// <summary>A catalog lock shows that something holds the fixture, not what; no process is signalled on the strength of a record.</summary>
public sealed class ListenerOwnershipTests
{
    [Fact]
    public async Task AMismatchedRecordNeverSignalsAnUnrelatedProcessEvenWhileAnotherProcessHoldsTheFixture()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron\n"));
        using Process unrelated = StartUnrelatedProcess();
        try
        {
            // Something legitimate holds the catalog, so the fixture reads as served; it is not a listener.
            using Praxis.Infrastructure.Persistence.SqliteCatalog holder = harness.Root.OpenCatalog(harness.Clock);
            Assert.True(harness.Root.IsServed());
            string discovery = Path.Combine(harness.Root.IntegrationDirectory, "logos.json");
            string record = Path.Combine(harness.Root.IntegrationDirectory, "listener.json");
            await File.WriteAllTextAsync(discovery, JsonSerializer.Serialize(new { processId = unrelated.Id }));

            // No ownership record at all: refused outright.
            InvalidOperationException none = await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Verb("stop", new { root = harness.Root.Path, waitMilliseconds = 500 }));
            Assert.Contains("did not start", none.Message, StringComparison.Ordinal);
            Assert.False(unrelated.HasExited);

            // A record naming the unrelated process, with a plausible start time and an instance it was never given.
            await File.WriteAllTextAsync(record, JsonSerializer.Serialize(new
            {
                processId = unrelated.Id,
                startedAt = unrelated.StartTime.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", System.Globalization.CultureInfo.InvariantCulture),
                instance = new string('a', 32),
                root = harness.Root.Path
            }));
            InvalidOperationException mismatched = await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Verb("stop", new { root = harness.Root.Path, waitMilliseconds = 500 }));
            Assert.Contains("was not signalled", mismatched.Message, StringComparison.Ordinal);
            Assert.False(unrelated.HasExited);
            Assert.True(harness.Root.IsServed());
        }
        finally
        {
            unrelated.Kill();
        }
    }

    [Fact]
    public async Task OrdinaryShutdownIsRequestedNotForcedAndLeavesNothingBehind()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron\n"));
        JsonElement started = ComponentHarness.Element(await harness.Verb("start", new { root = harness.Root.Path })).GetProperty("discovery");
        int processId = started.GetProperty("processId").GetInt32();
        using Process listener = Process.GetProcessById(processId);

        await harness.Verb("stop", new { root = harness.Root.Path });

        Assert.True(listener.WaitForExit(10_000), "the listener should exit by itself");
        Assert.False(harness.Root.IsServed());
        Assert.False(File.Exists(Path.Combine(harness.Root.IntegrationDirectory, "logos.json")));
        Assert.False(File.Exists(Path.Combine(harness.Root.IntegrationDirectory, "listener.json")));
        Assert.Empty(Directory.GetFiles(harness.Root.IntegrationDirectory, "stop-*"));
    }

    [Fact]
    public async Task ACancelledStartEndsTheProcessItStartedAndLeavesNoRecord()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron\n"));
        using CancellationTokenSource cancel = new(TimeSpan.FromMilliseconds(150));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Praxis.Api.Integration.FixtureDriver.RunAsync(
            "start", JsonSerializer.SerializeToElement(new { root = harness.Root.Path }), harness.Clock, cancel.Token));

        // The child was started here and is ended through its handle; nothing may keep the fixture or its records.
        Assert.True(SpinWait.SpinUntil(() => !harness.Root.IsServed(), TimeSpan.FromSeconds(15)));
        Assert.False(File.Exists(Path.Combine(harness.Root.IntegrationDirectory, "logos.json")));
        Assert.False(File.Exists(Path.Combine(harness.Root.IntegrationDirectory, "listener.json")));
    }

    [Fact]
    public async Task AStartThatFailsBecauseTheFixtureIsHeldLeavesTheHolderAlone()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron\n"));
        using Praxis.Infrastructure.Persistence.SqliteCatalog holder = harness.Root.OpenCatalog(harness.Clock);

        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Verb("start", new { root = harness.Root.Path }));

        Assert.True(harness.Root.IsServed());
        Assert.False(File.Exists(Path.Combine(harness.Root.IntegrationDirectory, "listener.json")));
    }

    private static Process StartUnrelatedProcess()
    {
        ProcessStartInfo start = OperatingSystem.IsWindows()
            ? new("ping", "-n 120 127.0.0.1")
            : new("sleep", "120");
        start.RedirectStandardOutput = true;
        start.UseShellExecute = false;
        return Process.Start(start)!;
    }
}
