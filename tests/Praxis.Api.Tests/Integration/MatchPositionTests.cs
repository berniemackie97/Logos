using Praxis.Application.Integration;
using Xunit;

namespace Praxis.Api.Tests.Integration;

/// <summary>The index's instance list must give the same counts and first offsets as SQLite's own highlighting.</summary>
public sealed class MatchPositionTests
{
    private static readonly (string Name, string Text)[] Corpus =
    [
        ("accents.md", "Éclair éclair ECLAIR eclair\n"),
        ("naive.md", "naïve café naive CAFE CAFÉ\n"),
        ("cjk.md", "日本語のテキスト 日本語 テキスト\n"),
        ("emoji.md", "🙂 heron 🙂 heron 🙂\n"),
        ("combining.md", "éclair heron éclair eclair\n"),
        ("folding.md", "ǆ ǅ Ǆ straße STRASSE strasse İstanbul istanbul ß\n"),
        ("private.md", "heron heron\n"),
        ("numbers.md", "heron42 42heron 42 ١٢٣ ²³ Ⅷ 4２\n"),
        ("punctuation.md", "don't can't heron-lime heron_lime heron.lime\n"),
        ("repeated.md", string.Concat(Enumerable.Repeat("heron lime ", 1500)) + "\n"),
        ("lines.md", "first line\nsecond heron line\r\nthird\theron\n"),
        ("late.md", string.Concat(Enumerable.Repeat("filler words here ", 400)) + "heron at the end\n")
    ];

    [Theory]
    [InlineData("heron")]
    [InlineData("eclair")]
    [InlineData("éclair")]
    [InlineData("ÉCLAIR")]
    [InlineData("naive")]
    [InlineData("café")]
    [InlineData("日本語")]
    [InlineData("テキスト")]
    [InlineData("istanbul")]
    [InlineData("straße")]
    [InlineData("strasse")]
    [InlineData("ǆ")]
    [InlineData("42")]
    [InlineData("heron42")]
    [InlineData("don")]
    [InlineData("lime")]
    [InlineData("ⅷ")]
    [InlineData("nowhere")]
    public async Task PositionsFromTheInstanceListMatchHighlighting(string term)
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(Corpus);
        using Praxis.Infrastructure.Persistence.SqliteCatalog catalog = harness.Root.OpenCatalog(harness.Clock);
        HashSet<Guid> all = [.. Corpus.Select(document => harness.SourceId(document.Name))];

        catalog.Scoped.WithView(all, view =>
        {
            Dictionary<Guid, TermMatch> fast = view.Match(term).ToDictionary(match => match.SourceId);

            // A divergence would be answered by highlighting; none of these should need it.
            Assert.Equal(0, view.HighlightFallbacks);
            Dictionary<Guid, TermMatch> reference = view.MatchByHighlighting(term).ToDictionary(match => match.SourceId);

            Assert.Equal(reference.Keys.Order(), fast.Keys.Order());
            foreach (Guid id in reference.Keys)
            {
                string name = Corpus.Single(document => harness.SourceId(document.Name) == id).Name;
                Assert.True(reference[id].Occurrences == fast[id].Occurrences && reference[id].FirstOffset == fast[id].FirstOffset,
                    $"{name}: highlight {reference[id]}, instance list {fast[id]}");
            }

            return true;
        });
    }
}
