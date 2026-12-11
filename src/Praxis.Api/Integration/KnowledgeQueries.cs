using System.Text;
using System.Text.Json;
using Praxis.Application.Integration;
using Praxis.Infrastructure.Persistence.Integration;

namespace Praxis.Api.Integration;

/// <summary>Search and citation resolution over one snapshot of a grant's effective view.</summary>
public static class KnowledgeQueries
{
    private const int MaximumHits = 20;
    private const int MaximumSourceFilter = 100;
    private const int MaximumCitationBytes = 4096;

    public static IReadOnlyList<Wire.Hit> Search(ScopedView view, Wire.SearchRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(request);
        string query = request.Query;
        if (string.IsNullOrWhiteSpace(query) || query.Any(char.IsControl) ||
            query.EnumerateRunes().Count() > QueryTerms.MaximumQueryRunes || request.Limit is < 1 or > MaximumHits)
        {
            throw Refusal.InvalidRequest();
        }

        HashSet<Guid>? filter = SourceFilter(request.SourceIds);
        IReadOnlyList<string> terms = QueryTerms.Split(query) ?? throw Refusal.InvalidRequest();
        EffectiveSource[] candidates = [.. view.Sources.Where(source => filter?.Contains(source.SourceId) != false)];
        if (terms.Count == 0 || candidates.Length == 0)
        {
            return [];
        }

        HashSet<Guid> wanted = [.. candidates.Select(source => source.SourceId)];
        ILookup<Guid, TermMatch> matches = terms.SelectMany(term => view.Match(term, cancellationToken)).Where(match => wanted.Contains(match.SourceId))
            .ToLookup(match => match.SourceId);

        // Whether any source has every term is decided from this grant's candidates only.
        EffectiveSource[] matched = [.. candidates.Where(source => matches[source.SourceId].Count() == terms.Count)];
        if (matched.Length == 0)
        {
            matched = [.. candidates.Where(source => matches[source.SourceId].Any())];
        }

        return [.. matched
            .Select(source =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return (Source: source, Text: view.Text(source), Matches: matches[source.SourceId].ToArray());
            })
            .OrderByDescending(found => found.Matches.Length)
            .ThenByDescending(found => LexicalRanking.Score(found.Matches.Select(match => match.Occurrences), found.Text.Length))
            .ThenBy(found => found.Source.SourceId.ToString("D"), StringComparer.Ordinal)
            .Take(request.Limit)
            .Select(found => Hit(found.Source, found.Text, TextRange.Passage(found.Text, found.Matches.Min(match => match.FirstOffset))))];
    }

    /// <summary>Every failure after authorization is the same not-found, so nothing about a source leaks.</summary>
    public static (string Title, int TextByteOffset, string Text) Open(ScopedView view, Wire.Citation citation)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(citation);
        RequireWellFormed(citation);
        EffectiveSource? source = view.Sources.SingleOrDefault(candidate => candidate.SourceId.ToString("D") == citation.SourceId);
        if (source is null || source.ItemId.ToString("D") != citation.ItemId || source.Revision != citation.RevisionId ||
            source.SourceDigest != citation.SourceDigest || source.ProcessorKey != citation.ProcessorKey ||
            source.TextDigest != citation.TextDigest)
        {
            throw Refusal.NotFound();
        }

        byte[] text = view.Text(source);
        TextRange range = new(citation.Locator.ByteOffset, citation.Locator.ByteLength);
        if (!range.Fits(text))
        {
            throw Refusal.NotFound();
        }

        TextRange window = range.OpenWindow(text);
        return (source.Title, window.Offset, Encoding.UTF8.GetString(text, window.Offset, window.Length));
    }

    private static Wire.Hit Hit(EffectiveSource source, byte[] text, TextRange range) => new(
        new Wire.Citation(source.SourceId.ToString("D"), source.ItemId.ToString("D"), source.Revision, source.SourceDigest,
            source.ProcessorKey, source.TextDigest, new Wire.Locator(range.Offset, range.Length)),
        source.Title, Encoding.UTF8.GetString(text, range.Offset, range.Length));

    private static HashSet<Guid>? SourceFilter(JsonElement sourceIds)
    {
        if (sourceIds.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        if (sourceIds.ValueKind != JsonValueKind.Array || sourceIds.GetArrayLength() is < 1 or > MaximumSourceFilter)
        {
            throw Refusal.InvalidRequest();
        }

        HashSet<Guid> filter = [];
        foreach (JsonElement element in sourceIds.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.String || !IsId(element.GetString()!) || !filter.Add(Guid.Parse(element.GetString()!)))
            {
                throw Refusal.InvalidRequest();
            }
        }

        return filter;
    }

    private static void RequireWellFormed(Wire.Citation citation)
    {
        if (!IsId(citation.SourceId) || !IsId(citation.ItemId) || citation.RevisionId < 1 || !IsDigest(citation.SourceDigest) ||
            citation.ProcessorKey != "source-text-v1" || !IsDigest(citation.TextDigest) ||
            citation.Locator.ByteOffset is < 0 or > 1_048_575 || citation.Locator.ByteLength is < 1 or > MaximumCitationBytes)
        {
            throw Refusal.InvalidRequest();
        }
    }

    private static bool IsId(string value) => Guid.TryParseExact(value, "D", out Guid id) && id.ToString("D") == value;

    private static bool IsDigest(string value) => value.Length == 64 && value.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));
}
