using Microsoft.Data.Sqlite;
using Praxis.Infrastructure.FileSystem;

namespace Praxis.Infrastructure.Persistence.Recovery;

/// <summary>A private, digest-checked copy pins the catalog bytes throughout projection, even if the source is replaced.</summary>
internal sealed class RecordExportSnapshot : IDisposable
{
    private readonly string directory;
    internal SqliteConnection Connection { get; }
    internal CatalogSnapshotReport Report { get; }

    private RecordExportSnapshot(string directory, SqliteConnection connection, CatalogSnapshotReport report) =>
        (this.directory, Connection, Report) = (directory, connection, report);

    internal static async Task<RecordExportSnapshot> OpenAsync(string snapshotDirectory, long maxBytes, CancellationToken token)
    {
        CatalogSnapshotReport report = await CatalogSnapshots.VerifyAsync(snapshotDirectory, maxBytes, token);
        SnapshotManifest manifest = SnapshotFiles.ReadSnapshotManifest(snapshotDirectory);
        if (manifest.CatalogVersion != 42)
        {
            throw new NotSupportedException("Record export v1 requires a schema-42 snapshot. Older snapshots retain their existing recovery path.");
        }
        if (manifest.CatalogSha256 != report.CatalogSha256 || manifest.CatalogLength < 0 || manifest.CatalogLength > maxBytes)
        {
            throw new InvalidDataException("The snapshot changed before its catalog could be pinned.");
        }
        token.ThrowIfCancellationRequested();
        string directory = Path.Combine(Path.GetTempPath(), "logos-record-export-" + Guid.NewGuid().ToString("N"));
        PrivateDirectory.Create(directory);
        SqliteConnection? connection = null;
        try
        {
            string path = Path.Combine(directory, "catalog.sqlite");
            await SnapshotFiles.CopyCheckedFileAsync(Path.Combine(snapshotDirectory, "catalog.sqlite"), path,
                manifest.CatalogLength, report.CatalogSha256, token);
            PrivateDirectory.RequireFile(path);
            connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());
            connection.Open();
            if (CatalogSchema.ReadVersion(connection) != manifest.CatalogVersion)
            {
                throw new InvalidDataException("The pinned catalog schema does not match its snapshot.");
            }
            return new RecordExportSnapshot(directory, connection, report);
        }
        catch
        {
            connection?.Dispose();
            Directory.Delete(directory, recursive: true);
            throw;
        }
    }

    public void Dispose()
    {
        Connection.Dispose();
        Directory.Delete(directory, recursive: true);
    }
}
