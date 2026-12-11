namespace Praxis.Application.Integration;

/// <summary>
/// Ranks one document from its own content and the query only, so that no other document can
/// change the order. Term frequency saturates and is normalized by the document's length against
/// a fixed constant rather than a corpus average.
/// </summary>
public static class LexicalRanking
{
    private const double Saturation = 1.2;
    private const double LengthWeight = 0.75;
    private const double ReferenceBytes = 8 * 1024;

    public static double Score(IEnumerable<int> termFrequencies, int documentBytes) =>
        termFrequencies.Where(frequency => frequency > 0).Sum(frequency =>
            frequency / (frequency + (Saturation * (1 - LengthWeight + (LengthWeight * documentBytes / ReferenceBytes)))));
}
