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

    /// <summary>The distinct terms, empty when nothing is searchable, or null when a limit is exceeded.</summary>
    public static IReadOnlyList<string>? Split(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        List<string> terms = [];
        StringBuilder term = new();
        int runes = 0;
        foreach (Rune rune in query.EnumerateRunes())
        {
            if (Rune.IsLetter(rune) || Rune.IsNumber(rune) || Rune.GetUnicodeCategory(rune) == UnicodeCategory.PrivateUse ||
                (term.Length > 0 && Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark))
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
