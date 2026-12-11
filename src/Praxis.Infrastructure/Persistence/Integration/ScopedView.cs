using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Praxis.Application.Integration;

namespace Praxis.Infrastructure.Persistence.Integration;

/// <summary>One snapshot of what a grant sees. Valid only inside the call that created it.</summary>
public sealed class ScopedView : IDisposable
{
    internal const string ProcessorKey = "source-text-v1";

    /// <summary>The most hits SQLite is asked to highlight in one document, which is quadratic in that number.</summary>
    private const int HighlightLimit = 2000;

    private readonly SqliteConnection connection;
    private readonly IReadOnlyList<ScopedRow> rows;
    private SqliteConnection? tokenizer;

    internal ScopedView(SqliteConnection connection, IReadOnlyList<ScopedRow> rows)
    {
        this.connection = connection;
        this.rows = rows;
        Sources = [.. rows.Select(row => row.Source)];
    }

    public IReadOnlyList<EffectiveSource> Sources { get; }

    /// <summary>The view's connection, so tests can run a statement that never ends and watch it be interrupted.</summary>
    internal SqliteConnection Connection => connection;

    /// <summary>How many documents were positioned by SQLite's highlighting instead of the instance list.</summary>
    internal int HighlightFallbacks { get; private set; }

    /// <summary>The stored extracted bytes that citations address.</summary>
    public byte[] Text(EffectiveSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return ReadText(connection, source.ItemId, source.Revision);
    }

    public void Dispose() => tokenizer?.Dispose();

    /// <summary>
    /// The visible sources whose text contains the term. Only the text column is matched, so a file
    /// name or path can neither produce a hit nor be probed. Occurrences and the first position come from
    /// the index's own instance list, so the work is linear in the text however often the term repeats.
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

        IReadOnlyList<string> tokens = Fold(term, cancellationToken);

        // One pass over each token's occurrences for every visible document at once. The instance list cannot be
        // narrowed to a document before it is read, so asking per document would read the whole list once per document.
        Dictionary<long, (int Count, int FirstToken)>[] occurrences = [.. tokens.Select(token => Instances(token, indexed.Keys, cancellationToken))];
        List<TermMatch> matches = [];
        foreach ((long rowId, EffectiveSource source) in indexed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (occurrences.Length == 0 || occurrences.Any(found => !found.ContainsKey(rowId)))
            {
                continue;
            }

            if (IsStale(source, rowId))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();

            TermMatch? found = tokens.Count == 1 ? Positioned(source, tokens[0], occurrences[0][rowId].Count, occurrences[0][rowId].FirstToken, cancellationToken) : null;
            found ??= Highlighted(source, rowId, term, occurrences.Min(each => each[rowId].Count), cancellationToken);
            if (found is not null)
            {
                matches.Add(found);
            }
        }

        return matches;
    }

    /// <summary>The reference the instance-list path must agree with: every document positioned by highlighting.</summary>
    internal IReadOnlyList<TermMatch> MatchByHighlighting(string term)
    {
        List<TermMatch> matches = [];
        foreach (ScopedRow row in rows.Where(row => row.IndexRow is not null))
        {
            if (!IsStale(row.Source, row.IndexRow!.Value) && Highlighted(row.Source, row.IndexRow.Value, term, 0, default) is { } found)
            {
                matches.Add(found);
            }
        }

        return matches;
    }

    /// <summary>For each given row that contains the folded token: how often, and the index of its first occurrence.</summary>
    private Dictionary<long, (int Count, int FirstToken)> Instances(string token, IEnumerable<long> rowIds, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long[] rows = [.. rowIds];
        using SqliteCommand command = connection.CreateCommand();
        string[] names = [.. rows.Select((_, index) => "$row" + index)];
        command.CommandText = "SELECT doc, count(*), min(\"offset\") FROM temp.text_instances " +
            $"WHERE term = $term AND col = 'content' AND doc IN ({string.Join(", ", names)}) GROUP BY doc";
        command.Parameters.AddWithValue("$term", token);
        for (int index = 0; index < rows.Length; index++)
        {
            command.Parameters.AddWithValue(names[index], rows[index]);
        }

        Dictionary<long, (int, int)> found = [];
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            found[reader.GetInt64(0)] = (reader.GetInt32(1), reader.GetInt32(2));
        }

        return found;
    }

    /// <summary>The index holds its own copy of the text; a copy that differs from the derivative is stale.</summary>
    private bool IsStale(EffectiveSource source, long rowId)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT content FROM text_search WHERE rowid = $row";
        command.Parameters.AddWithValue("$row", rowId);
        return command.ExecuteScalar() is not string copy || !Encoding.UTF8.GetBytes(copy).AsSpan().SequenceEqual(Text(source));
    }

    /// <summary>
    /// Turns the index's token position into a byte offset in the stored text, or null when the text does not split
    /// into tokens the way the index did, so the token found is not the term.
    /// </summary>
    private TermMatch? Positioned(EffectiveSource source, string token, int count, int firstToken, CancellationToken cancellationToken)
    {
        byte[] text = Text(source);
        return TextTokens.Find(text, firstToken, rune => Classify(rune, cancellationToken), cancellationToken) is { } range &&
            Fold(Encoding.UTF8.GetString(text, range.Offset, range.Length), cancellationToken) is [var folded] && folded == token
            ? new TermMatch(source.SourceId, count, range.Offset)
            : null;
    }

    /// <summary>
    /// SQLite's own highlighting, for the rare term that does not fold to one token or whose position could not be
    /// confirmed. Its cost grows with the square of the hits, so a document that might have more than the limit is refused.
    /// </summary>
    private TermMatch? Highlighted(EffectiveSource source, long rowId, string term, int hitBound, CancellationToken cancellationToken)
    {
        if (hitBound > HighlightLimit)
        {
            throw new IntegrationStoreException(new InvalidOperationException("The term cannot be positioned within the work bound."));
        }

        HighlightFallbacks++;

        // Random markers cannot collide with anything already written in a document.
        string open = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        string close = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        string query = "content : (\"" + term.Replace("\"", "\"\"", StringComparison.Ordinal) + "\")";
        cancellationToken.ThrowIfCancellationRequested();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT highlight(text_search, 1, $open, $close) FROM text_search WHERE text_search MATCH $query AND rowid = $row";
        command.Parameters.AddWithValue("$open", open);
        command.Parameters.AddWithValue("$close", close);
        command.Parameters.AddWithValue("$query", query);
        command.Parameters.AddWithValue("$row", rowId);
        if (command.ExecuteScalar() is not string marked || marked.IndexOf(open, StringComparison.Ordinal) is not (>= 0 and var first))
        {
            return null;
        }

        string plain = marked.Replace(open, "", StringComparison.Ordinal).Replace(close, "", StringComparison.Ordinal);
        return Encoding.UTF8.GetBytes(plain).AsSpan().SequenceEqual(Text(source))
            ? new TermMatch(source.SourceId, (marked.Length - plain.Length) / (open.Length + close.Length),
                Encoding.UTF8.GetByteCount(marked.AsSpan(0, first)))
            : null;
    }

    // What the tokenizer does with a code point depends on the SQLite build's Unicode tables, so each class is asked of
    // SQLite itself once and remembered: a code point alone makes a token (it can start one), or only "a" + it + "a"
    // stays one token (it continues one). Anything else separates tokens.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, TokenClass> Classes = new();

    // A code point not seen before costs a few statements on the tokenizer connection, which the deadline cannot
    // interrupt, so the token is looked at before each one.
    private TokenClass Classify(Rune rune, CancellationToken cancellationToken) =>
        Classes.TryGetValue(rune.Value, out TokenClass known) ? known : Classes.GetOrAdd(rune.Value, _ =>
        {
            string character = rune.ToString();
            if (Fold(character, cancellationToken).Count > 0)
            {
                return TokenClass.Start;
            }

            return Fold("a" + character + "a", cancellationToken).Count == 1 ? TokenClass.Continue : TokenClass.Separator;
        });

    /// <summary>The tokens the catalog's tokenizer produces for a text, in order, folded as the index stores them.</summary>
    private IReadOnlyList<string> Fold(string text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tokenizer is null)
        {
            tokenizer = new SqliteConnection("Data Source=:memory:");
            tokenizer.Open();
            using SqliteCommand create = tokenizer.CreateCommand();
            create.CommandText = "CREATE VIRTUAL TABLE scratch USING fts5(content, tokenize = 'unicode61'); " +
                "CREATE VIRTUAL TABLE scratch_instances USING fts5vocab(scratch, instance)";
            create.ExecuteNonQuery();
        }

        using (SqliteCommand clear = tokenizer.CreateCommand())
        {
            clear.CommandText = "DELETE FROM scratch";
            clear.ExecuteNonQuery();
        }

        using (SqliteCommand insert = tokenizer.CreateCommand())
        {
            insert.CommandText = "INSERT INTO scratch(content) VALUES ($text)";
            insert.Parameters.AddWithValue("$text", text);
            insert.ExecuteNonQuery();
        }

        using SqliteCommand read = tokenizer.CreateCommand();
        read.CommandText = "SELECT term FROM scratch_instances ORDER BY \"offset\"";
        using SqliteDataReader reader = read.ExecuteReader();
        List<string> tokens = [];
        while (reader.Read())
        {
            tokens.Add(reader.GetString(0));
        }

        return tokens;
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
