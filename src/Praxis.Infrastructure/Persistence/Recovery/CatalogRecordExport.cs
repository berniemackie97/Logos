using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Praxis.Infrastructure.FileSystem;

namespace Praxis.Infrastructure.Persistence.Recovery;

/// <summary>
/// Versioned, lossless record projections of a verified catalog snapshot. Recovery continues to use
/// CatalogSnapshots: this archive is not a database import format and cannot activate stored work.
/// </summary>
public static class CatalogRecordExport
{
    private const int FormatVersion = 1;
    private const int CatalogVersion = 42;
    private const int MaximumRowBytes = 16 * 1024 * 1024;
    private const int MaximumRows = 1_000_000;
    private const int MaximumManifestBytes = 16 * 1024;
    private static readonly (string File, string[] Tables)[] Groups =
    [
        ("conversations.jsonl", ["agent_backends", "agent_conversations", "agent_messages", "agent_tool_calls",
            "agent_proposals", "agent_artifacts", "agent_brain_recalls", "agent_runs", "agent_run_events",
            "agent_run_reviews", "agent_learning_attempts"]),
        ("memories.jsonl", ["agent_memories", "agent_chat_recaps", "agent_identity"]),
        ("skills.jsonl", ["agent_skill_revisions", "agent_skill_installs", "agent_skill_disabled", "agent_skill_experiences"])
    ];

    public static async Task<RecordExportManifest> ExportAsync(string snapshotDirectory, string destinationDirectory,
        long maxBytes, CancellationToken cancellationToken = default)
    {
        SnapshotFiles.ValidateBudget(maxBytes);
        cancellationToken.ThrowIfCancellationRequested();
        string destination = SnapshotFiles.ValidateNewDestination(destinationDirectory, snapshotDirectory);
        PrivateDirectory.Require(Path.GetDirectoryName(destination)!);
        CatalogSnapshotReport snapshot = await CatalogSnapshots.VerifyAsync(snapshotDirectory, maxBytes, cancellationToken);
        using SqliteConnection connection = OpenSnapshot(snapshotDirectory);
        string staging = SnapshotFiles.CreateStagingDirectory(destination);
        PrivateDirectory.Create(staging);
        List<RecordExportFile> files = [];
        long remaining = maxBytes;
        foreach ((string file, string[] tables) in Groups)
        {
            await using FileStream output = SnapshotFiles.OpenNewPrivateFile(Path.Combine(staging, file));
            RecordExportFile report = await ProjectAsync(connection, file, tables, output, remaining, cancellationToken);
            await output.FlushAsync(cancellationToken);
            output.Flush(flushToDisk: true);
            files.Add(report);
            remaining -= report.Bytes;
        }

        RecordExportManifest manifest = new(FormatVersion, CatalogVersion, snapshot.CatalogSha256, files);
        byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(manifest);
        if (metadata.Length > remaining)
        {
            throw new InvalidDataException("The record export exceeds its byte budget.");
        }
        await using (FileStream output = SnapshotFiles.OpenNewPrivateFile(Path.Combine(staging, "manifest.json")))
        {
            await output.WriteAsync(metadata, cancellationToken);
            await output.FlushAsync(cancellationToken);
            output.Flush(flushToDisk: true);
        }
        cancellationToken.ThrowIfCancellationRequested();
        Directory.Move(staging, destination);
        return manifest;
    }

    /// <summary>Checks file digests, counts and exact record equality with the bound, independently verified snapshot.</summary>
    public static async Task<RecordExportManifest> VerifyAsync(string snapshotDirectory, string exportDirectory,
        long maxBytes, CancellationToken cancellationToken = default)
    {
        SnapshotFiles.ValidateBudget(maxBytes);
        cancellationToken.ThrowIfCancellationRequested();
        PrivateDirectory.Require(exportDirectory);
        HashSet<string> allowed = Groups.Select(group => group.File).Append("manifest.json").ToHashSet(StringComparer.Ordinal);
        if (Directory.EnumerateFileSystemEntries(exportDirectory).Any(path => !allowed.Contains(Path.GetFileName(path))))
        {
            throw new InvalidDataException("The record export contains an unexpected entry.");
        }
        foreach (string file in allowed)
        {
            PrivateDirectory.RequireFile(Path.Combine(exportDirectory, file));
        }
        string manifestPath = Path.Combine(exportDirectory, "manifest.json");
        long remaining = maxBytes - new FileInfo(manifestPath).Length;
        if (remaining < 0 || new FileInfo(manifestPath).Length > MaximumManifestBytes)
        {
            throw new InvalidDataException("The record export manifest exceeds its byte budget.");
        }
        RecordExportManifest manifest;
        try
        {
            await using FileStream input = File.OpenRead(manifestPath);
            manifest = await JsonSerializer.DeserializeAsync<RecordExportManifest>(input, cancellationToken: cancellationToken)
                ?? throw new InvalidDataException("The record export manifest is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The record export manifest is malformed.", exception);
        }
        if (manifest.FormatVersion != FormatVersion || manifest.CatalogVersion != CatalogVersion || manifest.Files is null ||
            manifest.Files.Count != Groups.Length)
        {
            throw new InvalidDataException("The record export format is unsupported.");
        }
        CatalogSnapshotReport snapshot = await CatalogSnapshots.VerifyAsync(snapshotDirectory, maxBytes, cancellationToken);
        if (manifest.CatalogSha256 != snapshot.CatalogSha256)
        {
            throw new InvalidDataException("The record export belongs to another catalog snapshot.");
        }
        using SqliteConnection connection = OpenSnapshot(snapshotDirectory);
        for (int index = 0; index < Groups.Length; index++)
        {
            (string file, string[] tables) = Groups[index];
            RecordExportFile expected = manifest.Files[index];
            if (expected is null || expected.Name != file || expected.Bytes < 0 || expected.Bytes > remaining)
            {
                throw new InvalidDataException("The record export inventory or byte budget is invalid.");
            }
            (long length, string digest) = await SnapshotFiles.HashFileAsync(Path.Combine(exportDirectory, file), cancellationToken, expected.Bytes);
            RecordExportFile projected = await ProjectAsync(connection, file, tables, Stream.Null, remaining, cancellationToken);
            if (length != projected.Bytes || digest != projected.Sha256 || expected != projected)
            {
                throw new InvalidDataException("The record export does not match its snapshot.");
            }
            remaining -= expected.Bytes;
        }
        return manifest;
    }

    private static SqliteConnection OpenSnapshot(string directory)
    {
        SqliteConnection connection = new(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "catalog.sqlite"),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        try
        {
            connection.Open();
            if (CatalogSchema.ReadVersion(connection) != CatalogVersion)
            {
                throw new NotSupportedException("Record export v1 requires a schema-42 snapshot. Older snapshots retain their existing recovery path.");
            }
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static async Task<RecordExportFile> ProjectAsync(SqliteConnection connection, string file, string[] tables,
        Stream output, long maxBytes, CancellationToken token)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long rows = 0, bytes = 0;
        using CancellationTokenRegistration interrupt = token.Register(
            static state => SQLitePCL.raw.sqlite3_interrupt(((SqliteConnection)state!).Handle), connection);
        try
        {
            foreach (string table in tables)
            {
                token.ThrowIfCancellationRequested();
                // Table names are fixed above. Every selected table has a rowid; it also preserves
                // timestamp ties in the originating stores' history ordering.
                using SqliteCommand command = connection.CreateCommand($"SELECT * FROM {table} ORDER BY rowid");
                using SqliteDataReader reader = command.ExecuteReader();
                while (reader.Read())
                {
                    token.ThrowIfCancellationRequested();
                    using MemoryStream row = new();
                    using (Utf8JsonWriter writer = new(row))
                    {
                        writer.WriteStartObject();
                        writer.WriteString("table", table);
                        writer.WriteStartObject("values");
                        for (int column = 0; column < reader.FieldCount; column++)
                        {
                            token.ThrowIfCancellationRequested();
                            if (!reader.IsDBNull(column) && reader.GetFieldType(column) == typeof(string) &&
                                reader.GetChars(column, 0, null, 0, 0) > MaximumRowBytes / 6)
                            {
                                throw new InvalidDataException("A record export field exceeds its size limit.");
                            }
                            writer.WritePropertyName(reader.GetName(column));
                            object value = reader.GetValue(column);
                            if (value is byte[] blob && blob.Length > MaximumRowBytes / 2)
                            {
                                throw new InvalidDataException("A record export row exceeds its size limit.");
                            }
                            JsonSerializer.Serialize(writer, value is DBNull ? null : value);
                            if (writer.BytesCommitted + writer.BytesPending > MaximumRowBytes)
                            {
                                throw new InvalidDataException("A record export row exceeds its size limit.");
                            }
                        }
                        writer.WriteEndObject();
                        writer.WriteEndObject();
                    }
                    row.WriteByte((byte)'\n');
                    if (++rows > MaximumRows || row.Length > MaximumRowBytes || row.Length > maxBytes - bytes)
                    {
                        throw new InvalidDataException("The record export exceeds its row or byte budget.");
                    }
                    ReadOnlyMemory<byte> content = row.GetBuffer().AsMemory(0, (int)row.Length);
                    hash.AppendData(content.Span);
                    await output.WriteAsync(content, token);
                    bytes += row.Length;
                }
            }
        }
        catch (SqliteException) when (token.IsCancellationRequested)
        {
            throw new OperationCanceledException(token);
        }
        return new RecordExportFile(file, rows, bytes, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }
}
