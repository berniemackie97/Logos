using Praxis.Infrastructure.Intake;
using Praxis.Infrastructure.Persistence;
using Praxis.Infrastructure.Tests.Support;
using Xunit;

namespace Praxis.Infrastructure.Tests.Intake;

/// <summary>A folder whose identity cannot be established is never trusted, approved or scanned.</summary>
public sealed class FolderIdentityFailClosedTests : IDisposable
{
    private readonly string workspace = Path.Combine(TestPaths.Temp, "praxis-identity-" + Guid.NewGuid().ToString("N"));
    private readonly string dataRoot;
    private readonly string inbox;
    private string? identity = "device:1";

    public FolderIdentityFailClosedTests()
    {
        dataRoot = Path.Combine(workspace, "data");
        inbox = Path.Combine(workspace, "inbox");
        Directory.CreateDirectory(dataRoot);
        Directory.CreateDirectory(inbox);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(dataRoot, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(workspace, recursive: true);
    }

    [Fact]
    public async Task AFolderWithAKnownIdentityIsScannedAsBefore()
    {
        using SqliteCatalog catalog = SqliteCatalog.Open(dataRoot);
        WatchedFolderIntake monitor = NewMonitor(catalog);
        File.WriteAllText(Path.Combine(inbox, "a.md"), "alpha");

        await monitor.ReconcileAsync(DateTimeOffset.UtcNow);
        await monitor.ReconcileAsync(DateTimeOffset.UtcNow.AddSeconds(2));

        Assert.Single(catalog.Library.List());
        Assert.True(monitor.IsApprovedAndAvailable);
    }

    [Fact]
    public async Task AFolderWhoseIdentityCannotBeEstablishedIsNeverScannedOrApproved()
    {
        identity = null;
        using SqliteCatalog catalog = SqliteCatalog.Open(dataRoot);
        WatchedFolderIntake monitor = NewMonitor(catalog);
        File.WriteAllText(Path.Combine(inbox, "a.md"), "alpha");

        Assert.False(monitor.IsApprovedAndAvailable);
        Assert.Equal("reapproval_required", monitor.Snapshot().State);
        await monitor.ReconcileAsync(DateTimeOffset.UtcNow);
        await monitor.ReconcileAsync(DateTimeOffset.UtcNow.AddSeconds(2));
        Assert.Empty(catalog.Library.List());

        Assert.Throws<InvalidOperationException>(() => monitor.ApproveRoot(inbox));
        await monitor.ReconcileAsync(DateTimeOffset.UtcNow.AddSeconds(4));
        Assert.Empty(catalog.Library.List());
        Assert.False(monitor.IsApprovedAndAvailable);
    }

    [Fact]
    public async Task LosingTheAbilityToVerifyAnApprovedFolderStopsIntakeUntilItCanBeVerifiedAndApproved()
    {
        using SqliteCatalog catalog = SqliteCatalog.Open(dataRoot);
        WatchedFolderIntake monitor = NewMonitor(catalog);
        File.WriteAllText(Path.Combine(inbox, "a.md"), "alpha");
        await monitor.ReconcileAsync(DateTimeOffset.UtcNow);
        await monitor.ReconcileAsync(DateTimeOffset.UtcNow.AddSeconds(2));
        Assert.Single(catalog.Library.List());

        identity = null;
        File.WriteAllText(Path.Combine(inbox, "b.md"), "beta");
        await monitor.ReconcileAsync(DateTimeOffset.UtcNow.AddSeconds(4));
        await monitor.ReconcileAsync(DateTimeOffset.UtcNow.AddSeconds(6));
        Assert.Single(catalog.Library.List());
        Assert.Equal("reapproval_required", monitor.Snapshot().State);

        identity = "device:1";
        monitor.ApproveRoot(inbox);
        await monitor.ReconcileAsync(DateTimeOffset.UtcNow.AddSeconds(8));
        await monitor.ReconcileAsync(DateTimeOffset.UtcNow.AddSeconds(10));
        Assert.Equal(2, catalog.Library.List().Count);
    }

    [Fact]
    public async Task AReplacedFolderStillNeedsTheOwnersReapproval()
    {
        using SqliteCatalog catalog = SqliteCatalog.Open(dataRoot);
        WatchedFolderIntake monitor = NewMonitor(catalog);
        identity = "device:2";
        File.WriteAllText(Path.Combine(inbox, "a.md"), "alpha");

        await monitor.ReconcileAsync(DateTimeOffset.UtcNow);
        Assert.Empty(catalog.Library.List());
        Assert.Equal("reapproval_required", monitor.Snapshot().State);

        monitor.ApproveRoot(inbox);
        await monitor.ReconcileAsync(DateTimeOffset.UtcNow.AddSeconds(2));
        await monitor.ReconcileAsync(DateTimeOffset.UtcNow.AddSeconds(4));
        Assert.Single(catalog.Library.List());
    }

    private WatchedFolderIntake NewMonitor(SqliteCatalog catalog) =>
        new(catalog.Sources, catalog.Originals, catalog.DataDirectory, inbox, TimeSpan.Zero, TimeSpan.FromSeconds(10),
            identityReader: _ => identity);
}
