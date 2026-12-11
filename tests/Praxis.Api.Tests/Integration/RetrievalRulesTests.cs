using System.Text;
using Praxis.Application.Integration;
using Xunit;

namespace Praxis.Api.Tests.Integration;

public sealed class RetrievalRulesTests
{
    private static readonly byte[] Key = new byte[32];

    private static EffectiveSource Source(string id, int revision = 1, string title = "a.md", string text = "11") =>
        new(Guid.Parse(id), Guid.Parse("b0000000-0000-4000-8000-000000000001"), revision, new string('a', 64),
            "source-text-v1", new string(text[0], 64), title);

    [Fact]
    public void TheRevisionIgnoresOrderAndEveryIdentifyingFieldChangesIt()
    {
        EffectiveSource one = Source("a0000000-0000-4000-8000-000000000001");
        EffectiveSource two = Source("a0000000-0000-4000-8000-000000000002");
        string baseline = AuthorizationRevision.Compute(Key, [one, two]);

        Assert.Equal(43, baseline.Length);
        Assert.Equal(baseline, AuthorizationRevision.Compute(Key, [two, one]));
        Assert.NotEqual(baseline, AuthorizationRevision.Compute(Key, [one]));
        Assert.NotEqual(baseline, AuthorizationRevision.Compute(Key, [one with { Revision = 2 }, two]));
        Assert.NotEqual(baseline, AuthorizationRevision.Compute(Key, [one with { Title = "b.md" }, two]));
        Assert.NotEqual(baseline, AuthorizationRevision.Compute(Key, [one with { TextDigest = new string('9', 64) }, two]));
        Assert.NotEqual(baseline, AuthorizationRevision.Compute(Key, [one with { SourceDigest = new string('9', 64) }, two]));
        Assert.NotEqual(baseline, AuthorizationRevision.Compute([.. Enumerable.Repeat((byte)1, 32)], [one, two]));
    }

    [Fact]
    public void NeighbouringStringsCannotBeMadeToCollide()
    {
        EffectiveSource first = Source("a0000000-0000-4000-8000-000000000001", title: "ab");
        EffectiveSource second = Source("a0000000-0000-4000-8000-000000000002", title: "c");
        EffectiveSource shifted = first with { Title = "a" };
        EffectiveSource other = second with { Title = "bc" };

        Assert.NotEqual(AuthorizationRevision.Compute(Key, [first, second]), AuthorizationRevision.Compute(Key, [shifted, other]));
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("???", 0)]
    [InlineData("heron launch", 2)]
    [InlineData("Heron heron HERON", 1)]
    [InlineData("café €5", 2)]
    [InlineData("café", 1)]
    public void TermsAreRunsOfLettersAndNumbers(string query, int expected) =>
        Assert.Equal(expected, QueryTerms.Split(query)!.Count);

    [Fact]
    public void TermLimitsAreCountedInCodePoints()
    {
        Assert.NotNull(QueryTerms.Split(new string('a', 64)));
        Assert.Null(QueryTerms.Split(new string('a', 65)));
        Assert.NotNull(QueryTerms.Split(string.Concat(Enumerable.Repeat("\U00020000", 64))));
        Assert.Null(QueryTerms.Split(string.Concat(Enumerable.Repeat("\U00020000", 65))));
        Assert.NotNull(QueryTerms.Split(string.Join(' ', Enumerable.Range(0, 16).Select(i => "t" + i))));
        Assert.Null(QueryTerms.Split(string.Join(' ', Enumerable.Range(0, 17).Select(i => "t" + i))));
    }

    [Fact]
    public void RangesNeverSplitACharacter()
    {
        byte[] text = Encoding.UTF8.GetBytes("café €5 \U0001F680 end");
        Assert.True(new TextRange(3, 2).Fits(text));
        Assert.False(new TextRange(4, 1).Fits(text));
        Assert.False(new TextRange(3, 1).Fits(text));
        Assert.True(new TextRange(11, 4).Fits(text));
        Assert.False(new TextRange(11, 2).Fits(text));
        Assert.False(new TextRange(0, text.Length + 1).Fits(text));
        Assert.False(new TextRange(text.Length, 1).Fits(text));
        foreach (int match in Enumerable.Range(0, text.Length).Where(i => TextRange.IsBoundary(text, i) && i < text.Length))
        {
            TextRange passage = TextRange.Passage(text, match);
            Assert.True(passage.Fits(text));
            Assert.True(passage.Offset <= match && match < passage.Offset + passage.Length);
            Assert.True(passage.OpenWindow(text).Fits(text));
        }
    }

    [Fact]
    public void ARankDependsOnlyOnTheDocumentItself()
    {
        double alone = LexicalRanking.Score([3, 1], 2_000);

        Assert.Equal(alone, LexicalRanking.Score([3, 1], 2_000));
        Assert.True(alone > LexicalRanking.Score([3], 2_000));
        Assert.True(LexicalRanking.Score([3], 2_000) > LexicalRanking.Score([3], 200_000));
        Assert.True(LexicalRanking.Score([30], 2_000) < LexicalRanking.Score([1], 2_000) * 30);
    }
}
