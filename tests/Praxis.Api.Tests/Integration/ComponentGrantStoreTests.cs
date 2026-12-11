using Microsoft.Data.Sqlite;
using Praxis.Application.Integration;
using Praxis.Infrastructure.FileSystem;
using Praxis.Infrastructure.Persistence.Integration;
using Xunit;

namespace Praxis.Api.Tests.Integration;

public sealed class ComponentGrantStoreTests : IDisposable
{
    private readonly string directory = FileSystemPaths.Canonicalize(Directory.CreateTempSubdirectory("praxis-grants-").FullName);
    private readonly ManualClock clock = new(DateTimeOffset.UtcNow);

    public ComponentGrantStoreTests()
    {
        PrivateDirectory.Create(directory);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public void TheRevisionKeyPersistsAcrossOpensAndOnlyAnExplicitRotationChangesIt()
    {
        ComponentGrantStore store = ComponentGrantStore.Initialize(directory, "fixture", clock);
        byte[] first = store.RevisionKey();
        Assert.Equal(32, first.Length);

        Assert.Equal(first, ComponentGrantStore.Open(directory, "fixture", clock).RevisionKey());
        store.RotateRevisionKey();
        Assert.NotEqual(first, ComponentGrantStore.Open(directory, "fixture", clock).RevisionKey());
        Assert.Throws<InvalidOperationException>(() => ComponentGrantStore.Initialize(directory, "fixture", clock));
    }

    [Fact]
    public void AMissingOrDamagedKeyFailsClosedAndIsNeverRegenerated()
    {
        ComponentGrantStore.Initialize(directory, "fixture", clock);
        using (SqliteConnection connection = new($"Data Source={Path.Combine(directory, "integration.sqlite")};Pooling=False"))
        {
            connection.Open();
            using SqliteCommand damage = connection.CreateCommand();
            damage.CommandText = "UPDATE meta SET revision_key = zeroblob(5)";
            damage.ExecuteNonQuery();
        }

        Assert.Throws<InvalidDataException>(() => ComponentGrantStore.Open(directory, "fixture", clock));
        Assert.Throws<InvalidDataException>(() => ComponentGrantStore.Open(directory, "another-fixture", clock));
        // An owner-private directory that holds no catalog: the refusal is about the missing key, not about storage.
        string empty = Path.Combine(directory, "empty");
        PrivateDirectory.Create(empty);

        Assert.Throws<InvalidOperationException>(() => ComponentGrantStore.Open(empty, "fixture", clock));
    }

    [Fact]
    public void StorageThatIsNotOwnerPrivateIsRefusedBeforeAnythingInItIsTrusted()
    {
        // Inherits its permissions (Windows) or is group/other accessible (Unix); neither is owner-private.
        string shared = Path.Combine(directory, "shared");
        Directory.CreateDirectory(shared);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(shared, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        }

        Assert.Throws<UnauthorizedAccessException>(() => ComponentGrantStore.Open(shared, "fixture", clock));
        Assert.Throws<UnauthorizedAccessException>(() => ComponentGrantStore.Initialize(shared, "fixture", clock));
        Assert.Empty(Directory.GetFileSystemEntries(shared));
    }

    [Fact]
    public async Task ConcurrentPairingAndRenewalEachHaveExactlyOneWinner()
    {
        ComponentGrantStore store = ComponentGrantStore.Initialize(directory, "fixture", clock);
        (Guid grantId, string code) = store.CreateGrant([Guid.NewGuid()], clock.Now.AddDays(1));

        PairedCredential?[] pairs = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => store.Pair(code))));
        PairedCredential winner = Assert.Single(pairs, pair => pair is not null)!;
        IssuedToken?[] renewals = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => store.Renew(grantId, winner.RenewalSecret))));

        Assert.Single(renewals, token => token is not null);
        Assert.Equal(grantId, winner.GrantId);
    }

    [Fact]
    public void ExpiryAndLimitsAreEnforcedWhereGrantsAreMade()
    {
        ComponentGrantStore store = ComponentGrantStore.Initialize(directory, "fixture", clock);
        Guid[] many = [.. Enumerable.Range(0, 101).Select(_ => Guid.NewGuid())];

        Assert.Throws<ArgumentException>(() => store.CreateGrant([], clock.Now.AddDays(1)));
        Assert.Throws<ArgumentException>(() => store.CreateGrant(many, clock.Now.AddDays(1)));
        Assert.Throws<ArgumentException>(() => store.CreateGrant([many[0], many[0]], clock.Now.AddDays(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.CreateGrant([many[0]], clock.Now.AddDays(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => store.CreateGrant([many[0]], clock.Now.AddDays(91)));
        store.CreateGrant(many[..100], clock.Now.AddDays(90));
    }

    [Fact]
    public void SecretsAreCanonicalAndOnlyTheirDigestsAreStored()
    {
        ComponentGrantStore store = ComponentGrantStore.Initialize(directory, "fixture", clock);
        (_, string code) = store.CreateGrant([Guid.NewGuid()], clock.Now.AddDays(1));
        Assert.NotNull(ComponentSecret.Verifier(code));
        Assert.Null(ComponentSecret.Verifier(code[..42]));
        // A final character outside the canonical set encodes the same bytes differently.
        Assert.Null(ComponentSecret.Verifier(code[..42] + '1'));

        SqliteConnection.ClearAllPools();
        Assert.DoesNotContain(code, string.Concat(File.ReadAllBytes(Path.Combine(directory, "integration.sqlite")).Select(b => (char)b)), StringComparison.Ordinal);
    }
}
