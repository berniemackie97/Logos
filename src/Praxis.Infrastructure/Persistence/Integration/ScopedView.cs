using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Praxis.Application.Integration;

namespace Praxis.Infrastructure.Persistence.Integration;

/// <summary>One snapshot of what a grant sees. Valid only inside the call that created it.</summary>
public sealed class ScopedView
{
    internal const string ProcessorKey = "source-text-v1";

    private readonly SqliteConnection connection;
    private readonly IReadOnlyList<ScopedRow> rows;

    internal ScopedView(SqliteConnection connection, IReadOnlyList<ScopedRow> rows)
    {
        this.connection = connection;
        this.rows = rows;
        Sources = [.. rows.Select(row => row.Source)];
    }

    public IReadOnlyList<EffectiveSource> Sources { get; }

    /// <summary>The stored extracted bytes that citations address.</summary>
    public byte[] Text(EffectiveSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return ReadText(connection, source.ItemId, source.Revision);
    }

    /// <summary>
    /// The visible sources whose text contains the term. Only the text column is matched, so a file
    /// name or path can neither produce a hit nor be probed.
    /// </summary>
    public IReadOnlyList<TermMatch> Match(string term, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(term);
        Dictionary<long, EffectiveSource> indexed = rows.Where(row => row.IndexRow is not null)
            .ToDictionary(row => row.IndexRow!.Value, row => row.Source);
        if (indexed.Count == 0)
        {
            return [];
        }

        // Random markers cannot collide with anything already written in a document.
        string open = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        string close = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        string query = "content : (\"" + term.Replace("\"", "\"\"", StringComparison.Ordinal) + "\")";
        List<TermMatch> matches = [];

        // One statement per document: SQLite cannot be interrupted inside one, and highlighting a document with
        // very many hits is slow, so the deadline is honoured between documents.
        foreach ((long rowId, EffectiveSource source) in indexed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT highlight(text_search, 1, $open, $close) FROM text_search WHERE text_search MATCH $query AND rowid = $row";
            command.Parameters.AddWithValue("$open", open);
            command.Parameters.AddWithValue("$close", close);
            command.Parameters.AddWithValue("$query", query);
            command.Parameters.AddWithValue("$row", rowId);
            if (command.ExecuteScalar() is not string marked)
            {
                continue;
            }

            int first = marked.IndexOf(open, StringComparison.Ordinal);
            if (first < 0)
            {
                continue;
            }

            // The index holds its own copy of the text; a copy that differs from the derivative is stale.
            string plain = marked.Replace(open, "", StringComparison.Ordinal).Replace(close, "", StringComparison.Ordinal);
            if (!Encoding.UTF8.GetBytes(plain).AsSpan().SequenceEqual(Text(source)))
            {
                continue;
            }

            matches.Add(new TermMatch(source.SourceId, (marked.Length - plain.Length) / (open.Length + close.Length),
                Encoding.UTF8.GetByteCount(marked.AsSpan(0, first))));
        }

        return matches;
    }

    internal static byte[] ReadText(SqliteConnection connection, Guid itemId, int revision)
    {
        using SqliteCommand command = connection.CreateCommand("""
            SELECT CAST(content AS BLOB) FROM text_derivatives
            WHERE item_id = $item AND revision = $revision AND processor_key = 'source-text-v1' AND outcome = 'completed'
            """);
        command.Parameters.AddWithValue("$item", itemId.ToString("D"));
        command.Parameters.AddWithValue("$revision", revision);
        return (byte[])command.ExecuteScalar()!;
    }
}
