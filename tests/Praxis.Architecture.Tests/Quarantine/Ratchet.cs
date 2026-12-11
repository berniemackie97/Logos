namespace Praxis.Architecture.Tests.Quarantine;

/// <summary>Compares live dependencies with the baseline. Both differences are failures.</summary>
internal static class Ratchet
{
    /// <returns>Dependencies not in the baseline, and baseline lines that no longer exist.</returns>
    internal static (string[] Added, string[] Stale) Compare(
        IReadOnlySet<DependencyEdge> actual, IEnumerable<string> baseline)
    {
        string[] live = [.. actual.Select(edge => edge.ToString())];
        string[] listed = [.. baseline];
        return ([.. live.Except(listed, StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            [.. listed.Except(live, StringComparer.Ordinal).Order(StringComparer.Ordinal)]);
    }
}
