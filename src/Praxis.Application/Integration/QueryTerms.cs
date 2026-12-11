using System.Globalization;
using System.Text;

namespace Praxis.Application.Integration;

/// <summary>
/// Splits a component's search query into terms: runs of letters and numbers, counted by code
/// point, with combining marks kept inside their term (matching the catalog's tokenizer).
/// </summary>
public static class QueryTerms
{
    public const int MaximumQueryRunes = 256;
    public const int MaximumTerms = 16;
    public const int MaximumTermRunes = 64;

    /// <summary>
    /// Whether a code point belongs to a term: a letter, a number or a private-use character, or a combining
    /// mark that follows one. The same rule splits stored text into tokens, so offsets agree with matching.
    /// </summary>
    public static bool IsTokenRune(Rune rune, bool insideToken) =>
        Rune.IsLetter(rune) || Rune.IsNumber(rune) || Rune.GetUnicodeCategory(rune) == UnicodeCategory.PrivateUse ||
        (insideToken && Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark);

    /// <summary>The distinct terms, empty when nothing is searchable, or null when a limit is exceeded.</summary>
    public static IReadOnlyList<string>? Split(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        List<string> terms = [];
        StringBuilder term = new();
        int runes = 0;
        foreach (Rune rune in query.EnumerateRunes())
        {
            if (IsTokenRune(rune, term.Length > 0))
            {
                term.Append(rune.ToString());
                if (++runes > MaximumTermRunes)
                {
                    return null;
                }
            }
            else if (term.Length > 0)
            {
                terms.Add(term.ToString());
                term.Clear();
                runes = 0;
            }
        }

        if (term.Length > 0)
        {
            terms.Add(term.ToString());
        }

        return terms.Count > MaximumTerms ? null : [.. terms.Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
