using System.Text.Json;
using Praxis.Infrastructure.FileSystem;

namespace Praxis.Infrastructure.Persistence.Integration;

/// <summary>
/// A disposable root that a Logos command created for synthetic data: the only kind of root the
/// component listener serves (ADR 0021 amendment 1). The checks reduce mistakes; they cannot prove
/// the content is synthetic.
/// </summary>
public sealed class FixtureRoot
{
    private const string MarkerName = "fixture.json";
    private const string CatalogSetting = "integration_fixture_id";

    private FixtureRoot(string path, string fixtureId)
    {
        Path = path;
        FixtureId = fixtureId;
    }

    public string Path { get; }

    public string FixtureId { get; }

    public string CatalogDirectory => System.IO.Path.Combine(Path, "catalog");

    public string IntegrationDirectory => System.IO.Path.Combine(Path, "integration");

    public string SourceDirectory => System.IO.Path.Combine(Path, "sources");

    /// <summary>Creates a fixture in a directory that does not exist yet or is empty.</summary>
    public static FixtureRoot Create(string path, TimeProvider clock)
    {
        string root = Canonical(path);
        RequireOutsideOwnerData(root);
        if (File.Exists(root) || (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any()))
        {
            throw new InvalidOperationException("A fixture root must be new or empty; an existing catalog is never adopted.");
        }

        FixtureRoot fixture = new(root, Guid.NewGuid().ToString("N"));
        foreach (string directory in new[] { root, fixture.CatalogDirectory, fixture.IntegrationDirectory, fixture.SourceDirectory })
        {
            PrivateDirectory.Create(directory);
        }

        using (SqliteCatalog catalog = SqliteCatalog.Open(fixture.CatalogDirectory, clock))
        {
            catalog.Settings.Write(CatalogSetting, fixture.FixtureId);
        }

        ComponentGrantStore.Initialize(fixture.IntegrationDirectory, fixture.FixtureId, clock);
        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (StreamWriter marker = new(System.IO.Path.Combine(root, MarkerName), System.Text.Encoding.UTF8, options))
        {
            marker.Write(JsonSerializer.Serialize(new Marker(root, DirectoryIdentity.Read(root), fixture.FixtureId)));
        }

        return fixture;
    }

    /// <summary>
    /// Checks the marker against the directory it is in. Opening the catalog additionally proves
    /// that the catalog was created with this fixture.
    /// </summary>
    public static FixtureRoot Validate(string path)
    {
        string root = Canonical(path);
        RequireOutsideOwnerData(root);
        string markerPath = System.IO.Path.Combine(root, MarkerName);
        if (!Directory.Exists(root) || !File.Exists(markerPath) || IsLink(markerPath))
        {
            throw new InvalidDataException("The directory is not a Logos fixture root.");
        }

        PrivateDirectory.Require(root);
        PrivateDirectory.RequireFile(markerPath);

        Marker marker = JsonSerializer.Deserialize<Marker>(File.ReadAllText(markerPath))
            ?? throw new InvalidDataException("The fixture marker is empty.");
        if (marker.Path != root || marker.Identity != DirectoryIdentity.Read(root))
        {
            throw new InvalidDataException("The fixture marker belongs to a different directory.");
        }

        FixtureRoot fixture = new(root, marker.FixtureId);
        foreach (string directory in new[] { fixture.CatalogDirectory, fixture.IntegrationDirectory, fixture.SourceDirectory })
        {
            if (!Directory.Exists(directory) || IsLink(directory))
            {
                throw new InvalidDataException("The fixture layout is incomplete or linked.");
            }

            PrivateDirectory.Require(directory);
        }

        return fixture;
    }

    /// <summary>
    /// Opens the fixture's catalog, which this process then owns exclusively. The catalog must already carry this
    /// fixture's identifier; that is read before the schema is prepared, so a catalog that is not this fixture's is
    /// refused unmodified.
    /// </summary>
    public SqliteCatalog OpenCatalog(TimeProvider clock)
    {
        string database = System.IO.Path.Combine(CatalogDirectory, Praxis.Infrastructure.Persistence.CatalogDirectory.DatabaseFile);
        if (File.Exists(database))
        {
            PrivateDirectory.RequireDatabase(database);
        }

        return OpenChecked(clock);
    }

    private SqliteCatalog OpenChecked(TimeProvider clock) => SqliteCatalog.OpenExisting(CatalogDirectory, clock, connection =>
    {
        try
        {
            using Microsoft.Data.Sqlite.SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT value FROM runtime_settings WHERE key = $key";
            command.Parameters.AddWithValue("$key", CatalogSetting);
            return command.ExecuteScalar() as string == FixtureId;
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            return false;
        }
    });

    /// <summary>
    /// Whether a process holds this fixture's catalog, which is what a running listener does. Unlike a discovery
    /// file, which a crash leaves behind, the lock cannot outlive its holder.
    /// </summary>
    public bool IsServed()
    {
        string lockPath = System.IO.Path.Combine(CatalogDirectory, Praxis.Infrastructure.Persistence.CatalogDirectory.LockFile);
        if (!File.Exists(lockPath))
        {
            return false;
        }

        try
        {
            using FileStream probe = new(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    public ComponentGrantStore OpenGrants(TimeProvider clock) => ComponentGrantStore.Open(IntegrationDirectory, FixtureId, clock);

    private static string Canonical(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !System.IO.Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException("A fixture root must be an absolute path.", nameof(path));
        }

        string trimmed = System.IO.Path.TrimEndingDirectorySeparator(path);
        string canonical = FileSystemPaths.Canonicalize(trimmed);
        return canonical == trimmed
            ? canonical
            : throw new InvalidDataException("A fixture root must be canonical: no links, '.' or '..' anywhere in the path.");
    }

    private static void RequireOutsideOwnerData(string root)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] locations = OperatingSystem.IsMacOS()
            ? [.. new[] { "Library/Application Support", "Library/Containers", "Documents", "Desktop", ".t3" }
                .Select(name => System.IO.Path.Combine(home, name))]
            :
            [
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Praxis"),
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Praxis"),
                System.IO.Path.Combine(home, "Documents"), System.IO.Path.Combine(home, "Desktop"), System.IO.Path.Combine(home, ".t3")
            ];
        if (Within(home, root) || locations.Any(location => Within(root, location) || Within(location, root)))
        {
            throw new InvalidDataException("A fixture root cannot be inside, or contain, a location that holds owner data.");
        }
    }

    private static bool Within(string child, string parent)
    {
        StringComparison comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        string prefix = System.IO.Path.TrimEndingDirectorySeparator(parent) + System.IO.Path.DirectorySeparatorChar;
        return string.Equals(child, parent, comparison) || child.StartsWith(prefix, comparison);
    }

    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private sealed record Marker(string Path, string Identity, string FixtureId);
}
