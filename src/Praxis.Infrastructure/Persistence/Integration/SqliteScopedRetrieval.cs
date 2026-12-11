using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Praxis.Application.Integration;

namespace Praxis.Infrastructure.Persistence.Integration;

/// <summary>
/// The catalog as a component grant may see it: active sources, their latest completed text, minus
/// sources the owner pinned local-only. Each call reads one snapshot. The grant's allowlist only
/// narrows this, and nothing outside the resulting set influences a result.
/// </summary>
public sealed class SqliteScopedRetrieval
{
    private readonly CatalogDatabase database;
    // Hashing up to 100 documents on every authorization poll would be wasteful; a derivative row
    // is never updated, so its digest is fixed for its creation time.
    private readonly ConcurrentDictionary<(Guid Item, int Revision, string Created), string> textDigests = new();

    internal SqliteScopedRetrieval(CatalogDatabase database) => this.database = database;

    /// <summary>Every source that a grant could currently name.</summary>
    public IReadOnlyList<GrantableSource> GrantableSources() => Guarded(() => database.ExecuteSnapshot(connection =>
        ReadSources(connection, null).Select(row => new GrantableSource(row.Source.SourceId, row.Source.Title)).ToArray()));

    /// <summary>Runs work against the effective set of these sources, within one catalog snapshot.</summary>
    public T WithView<T>(IReadOnlySet<Guid> allowed, Func<ScopedView, T> work)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        ArgumentNullException.ThrowIfNull(work);
        return Guarded(() => database.ExecuteSnapshot(connection => work(new ScopedView(connection, ReadSources(connection, allowed)))));
    }

    private static T Guarded<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (SqliteException exception)
        {
            throw new IntegrationStoreException(exception);
        }
    }

    private List<ScopedRow> ReadSources(SqliteConnection connection, IReadOnlySet<Guid>? allowed)
    {
        using SqliteCommand command = connection.CreateCommand("""
            SELECT s.source_id, v.item_id, v.revision, v.digest, s.locator, d.created_utc, k.rowid
            FROM sources s
            JOIN items i ON i.source_id = s.source_id
            JOIN item_versions v ON v.item_id = i.item_id
                AND v.revision = (SELECT MAX(latest.revision) FROM item_versions latest WHERE latest.item_id = i.item_id)
            JOIN text_derivatives d ON d.item_id = v.item_id AND d.revision = v.revision
                AND d.processor_key = 'source-text-v1' AND d.outcome = 'completed' AND d.source_digest = v.digest
            JOIN processing_jobs j ON j.item_id = d.item_id AND j.revision = d.revision
                AND j.processor_key = d.processor_key AND j.state = 'completed'
            LEFT JOIN search_index_keys k ON k.item_id = v.item_id AND k.revision = v.revision AND k.source_id = s.source_id
            LEFT JOIN source_categories c ON c.source_id = s.source_id
            WHERE s.status = 'active' AND COALESCE(c.local_only, 0) = 0
            """);
        List<(Guid Source, Guid Item, int Revision, string Digest, string Locator, string Created, long? Row)> found = [];
        using (SqliteDataReader reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                Guid sourceId = Guid.Parse(reader.GetString(0));
                if (allowed is null || allowed.Contains(sourceId))
                {
                    found.Add((sourceId, Guid.Parse(reader.GetString(1)), reader.GetInt32(2), reader.GetString(3),
                        reader.GetString(4), reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetInt64(6)));
                }
            }
        }

        return [.. found.Select(row => new ScopedRow(
            new EffectiveSource(row.Source, row.Item, row.Revision, row.Digest, ScopedView.ProcessorKey,
                textDigests.GetOrAdd((row.Item, row.Revision, row.Created), _ => Digest(ScopedView.ReadText(connection, row.Item, row.Revision))),
                Title(row.Locator)),
            row.Row))];
    }

    private static string Digest(byte[] text) => Convert.ToHexStringLower(SHA256.HashData(text));

    // A file name only: never a path, and none of the characters the contract forbids.
    private static string Title(string locator)
    {
        StringBuilder title = new();
        foreach (Rune rune in Path.GetFileName(locator).EnumerateRunes().Take(255))
        {
            title.Append(rune.Value < 0x20 || rune.Value == '\\' || rune.Value == '/' ? "_" : rune.ToString());
        }

        return title.Length == 0 ? "untitled" : title.ToString();
    }
}
