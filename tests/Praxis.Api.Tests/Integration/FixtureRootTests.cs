using Microsoft.Data.Sqlite;
using Praxis.Api.Integration;
using Praxis.Infrastructure.FileSystem;
using Praxis.Infrastructure.Persistence;
using Praxis.Infrastructure.Persistence.Integration;
using Xunit;

namespace Praxis.Api.Tests.Integration;

[Collection("Console")]
public sealed class FixtureRootTests : IDisposable
{
    private readonly string workspace = FileSystemPaths.Canonicalize(Directory.CreateTempSubdirectory("praxis-fixture-").FullName);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(workspace, recursive: true);
    }

    [Fact]
    public async Task ListenerStartsOnlyOnAFixtureRootTheCommandCreated()
    {
        string plain = Path.Combine(workspace, "plain");
        Directory.CreateDirectory(plain);

        Assert.ThrowsAny<Exception>(() => FixtureRoot.Validate(plain));
        await Assert.ThrowsAsync<InvalidDataException>(() => ComponentListener.StartAsync(plain, Path.Combine(workspace, "d.json"), 0, TimeProvider.System, default));
    }

    [Fact]
    public void ARootThatAlreadyHoldsAnythingIsNeverAdopted()
    {
        string existing = Path.Combine(workspace, "existing");
        using (SqliteCatalog.Open(CreatePrivate(existing)))
        {
        }

        Assert.Throws<InvalidOperationException>(() => FixtureRoot.Create(existing, TimeProvider.System));
        Assert.Throws<ArgumentException>(() => FixtureRoot.Create("relative/root", TimeProvider.System));
    }

    [Fact]
    public void ACopiedMarkerDoesNotMakeAnotherDirectoryAFixture()
    {
        FixtureRoot original = FixtureRoot.Create(Path.Combine(workspace, "one"), TimeProvider.System);
        string copy = CreatePrivate(Path.Combine(workspace, "two"));
        File.Copy(Path.Combine(original.Path, "fixture.json"), Path.Combine(copy, "fixture.json"));
        foreach (string directory in new[] { "catalog", "integration", "sources" })
        {
            CreatePrivate(Path.Combine(copy, directory));
        }

        Assert.Throws<InvalidDataException>(() => FixtureRoot.Validate(copy));
    }

    [Fact]
    public void ARootReachedThroughALinkIsRefused()
    {
        FixtureRoot real = FixtureRoot.Create(Path.Combine(workspace, "real"), TimeProvider.System);
        string link = Path.Combine(workspace, "link");
        Directory.CreateSymbolicLink(link, real.Path);

        Assert.Throws<InvalidDataException>(() => FixtureRoot.Validate(link));
        Assert.Throws<InvalidDataException>(() => FixtureRoot.Create(Path.Combine(link, "inner"), TimeProvider.System));
    }

    [Fact]
    public void LocationsHoldingOwnerDataAreRefusedBeforeAnythingIsCreated()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] refused = [Path.Combine(home, "Documents", "praxis-fixture-probe"), Path.Combine(home, "Desktop", "praxis-fixture-probe"), home];

        foreach (string path in refused)
        {
            Assert.Throws<InvalidDataException>(() => FixtureRoot.Create(path, TimeProvider.System));
            Assert.False(Directory.Exists(Path.Combine(path, "catalog")));
        }
    }

    [Fact]
    public void AnExposedRootOrALayoutWithALinkIsRefused()
    {
        FixtureRoot root = FixtureRoot.Create(Path.Combine(workspace, "root"), TimeProvider.System);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(root.Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead);
            Assert.Throws<UnauthorizedAccessException>(() => FixtureRoot.Validate(root.Path));
            File.SetUnixFileMode(root.Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Directory.Delete(root.IntegrationDirectory, recursive: true);
        Directory.CreateSymbolicLink(root.IntegrationDirectory, root.SourceDirectory);
        Assert.Throws<InvalidDataException>(() => FixtureRoot.Validate(root.Path));
    }

    [Fact]
    public void ACatalogFromAnotherFixtureIsNotOpened()
    {
        FixtureRoot root = FixtureRoot.Create(Path.Combine(workspace, "root"), TimeProvider.System);
        using (SqliteCatalog catalog = SqliteCatalog.Open(root.CatalogDirectory))
        {
            catalog.Settings.Write("integration_fixture_id", Guid.NewGuid().ToString("N"));
        }

        Assert.Throws<InvalidDataException>(() => root.OpenCatalog(TimeProvider.System));
    }

    [Fact]
    public void ACatalogThatIsNotTheFixturesIsRefusedBeforeItCanBeMigrated()
    {
        FixtureRoot root = FixtureRoot.Create(Path.Combine(workspace, "root"), TimeProvider.System);
        string database = Path.Combine(root.CatalogDirectory, "catalog.sqlite");
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(database);
        foreach (string sidecar in Directory.EnumerateFiles(root.CatalogDirectory, "catalog.sqlite-*"))
        {
            File.Delete(sidecar);
        }

        using (Microsoft.Data.Sqlite.SqliteConnection foreign = new($"Data Source={database};Pooling=False"))
        {
            foreign.Open();
            using Microsoft.Data.Sqlite.SqliteCommand create = foreign.CreateCommand();
            create.CommandText = "CREATE TABLE unrelated (x INTEGER); PRAGMA user_version = 3; PRAGMA journal_mode = DELETE";
            create.ExecuteNonQuery();
        }

        byte[] before = File.ReadAllBytes(database);
        Assert.Throws<InvalidDataException>(() => root.OpenCatalog(TimeProvider.System));

        Assert.Equal(before, File.ReadAllBytes(database));
    }

    [Fact]
    public void ACatalogThatIsMissingIsNotCreated()
    {
        FixtureRoot root = FixtureRoot.Create(Path.Combine(workspace, "root"), TimeProvider.System);
        string database = Path.Combine(root.CatalogDirectory, "catalog.sqlite");
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(database);
        foreach (string sidecar in Directory.EnumerateFiles(root.CatalogDirectory, "catalog.sqlite-*"))
        {
            File.Delete(sidecar);
        }

        Assert.Throws<FileNotFoundException>(() => root.OpenCatalog(TimeProvider.System));
        Assert.False(File.Exists(database));
    }

    [Fact]
    public async Task TheListenerIsOffUnlessExplicitlyEnabled()
    {
        FixtureRoot root = FixtureRoot.Create(Path.Combine(workspace, "root"), TimeProvider.System);
        StringWriter error = new();
        TextWriter previous = Console.Error;
        Console.SetError(error);
        try
        {
            Assert.Equal(1, await IntegrationCommands.RunAsync(["serve", "--root", root.Path], TimeProvider.System, default));
        }
        finally
        {
            Console.SetError(previous);
        }

        Assert.Contains("off unless", error.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(root.IntegrationDirectory, "logos.json")));
    }

    private static string CreatePrivate(string path)
    {
        Directory.CreateDirectory(path);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }
}
