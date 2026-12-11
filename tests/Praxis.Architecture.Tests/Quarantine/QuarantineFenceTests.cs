using Xunit;

namespace Praxis.Architecture.Tests.Quarantine;

/// <summary>
/// Freezes the dependency debt on the assistant platform being separated from Logos.
/// Every file is held to the rule unless <c>platform-files.txt</c> names it, so new folders and
/// new files, including ones placed beside platform code, are covered by default.
/// <c>dependency-baseline.txt</c> must match the live dependencies exactly: it can gain a line
/// only through a visible edit, and a removed dependency has to be removed from it.
/// </summary>
public sealed class QuarantineFenceTests
{
    private static readonly Lazy<IReadOnlySet<DependencyEdge>> Live = new(() =>
        DependencyAnalyzer.Analyze(RepositoryProjects.Load(), Lines("platform-files.txt").ToHashSet(StringComparer.Ordinal)));

    [Fact]
    public void NoFileGainsADependencyOnTheAssistantPlatform()
    {
        string[] added = Ratchet.Compare(Live.Value, Lines("dependency-baseline.txt")).Added;
        Assert.True(added.Length == 0,
            "New dependencies on the quarantined assistant platform. Remove them:\n" + string.Join('\n', added));
    }

    [Fact]
    public void TheBaselineListsOnlyLiveDependencies()
    {
        string[] stale = Ratchet.Compare(Live.Value, Lines("dependency-baseline.txt")).Stale;
        Assert.True(stale.Length == 0,
            "These dependencies are gone. Delete them from dependency-baseline.txt:\n" + string.Join('\n', stale));
    }

    [Fact]
    public void ThePlatformListNamesOnlyExistingFiles() =>
        Assert.DoesNotContain(Lines("platform-files.txt"),
            path => !File.Exists(Path.Combine(SourceTree.Root, path)));

    private static IEnumerable<string> Lines(string name) =>
        File.ReadLines(Path.Combine(SourceTree.Root, "tests", "Praxis.Architecture.Tests", "Quarantine", name))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'));
}
