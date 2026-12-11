using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Praxis.Domain.Knowledge;

/// <summary>
/// Derives knowledge regions from the owner's folder structure, the strongest grouping evidence
/// Praxis has before relations are reviewed: a repository or folder the owner made is a region,
/// its subfolders are child regions. Generic code containers such as <c>src</c> are looked through
/// so a solution's projects become the children. Keys are root-relative, so identities stay stable
/// across rebuilds and machines.
/// </summary>
public static partial class RegionPaths
{
    private static readonly HashSet<string> Containers = new(StringComparer.OrdinalIgnoreCase)
    {
        "src", "source", "sources", "lib", "libs", "app", "apps", "packages", "projects", "modules", "services"
    };

    /// <summary>The placement of <paramref name="locator"/> under the deepest root containing it, or null.</summary>
    public static RegionPlacement? Place(string locator, IReadOnlyList<string> roots)
    {
        locator = Slash(locator);
        string? root = null;
        foreach (string candidate in roots.Select(Slash))
        {
            if (locator.Length > candidate.Length + 1 && locator.StartsWith(candidate, PathComparison)
                && locator[candidate.Length] == '/' && (root is null || candidate.Length > root.Length))
            {
                root = candidate;
            }
        }

        if (root is null)
        {
            return null;
        }

        string rootName = root[(root.LastIndexOf('/') + 1)..];
        string[] segments = locator[(root.Length + 1)..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length <= 1)
        {
            return new RegionPlacement(rootName + "/", "Loose files in " + Label(rootName), true, null, null);
        }

        string topKey = rootName + "/" + segments[0];
        if (segments.Length == 2)
        {
            return new RegionPlacement(topKey, Label(segments[0]), false, null, null);
        }

        // Dot-folders (.github, .vscode, .claude) hold configuration, not a subject: their files
        // belong to the top region without forming a child region of their own.
        string child = segments[1];
        if (child.StartsWith('.'))
        {
            return new RegionPlacement(topKey, Label(segments[0]), false, null, null);
        }

        return Containers.Contains(child) && segments.Length >= 4
            ? new RegionPlacement(topKey, Label(segments[0]), false, topKey + "/" + child + "/" + segments[2], Label(segments[2]))
            : new RegionPlacement(topKey, Label(segments[0]), false, topKey + "/" + child, Label(child));
    }

    /// <summary>The absolute folder of a non-loose top region, for matching repository maps.</summary>
    public static string? TopFolder(string locator, IReadOnlyList<string> roots, RegionPlacement placement)
    {
        if (placement.Loose)
        {
            return null;
        }

        string slashed = Slash(locator);
        string? root = roots.Select(Slash).Where(candidate => slashed.StartsWith(candidate + "/", PathComparison))
            .OrderByDescending(candidate => candidate.Length).FirstOrDefault();
        // Return the folder in the caller's own spelling so it matches records stored from the same locators.
        return root is null ? null : locator[..(root.Length + 1 + slashed[(root.Length + 1)..].Split('/')[0].Length)];
    }

    // Windows paths compare without regard to case; elsewhere a different case is a different folder.
    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    // Keys are root-relative with '/', whatever the platform's separator. Where the separator is
    // already '/', nothing changes; a backslash is an ordinary file-name character there.
    private static string Slash(string path) =>
        Path.DirectorySeparatorChar == '/' ? path : path.Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>A stable opaque identity for a region key.</summary>
    public static string Id(string key) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32];

    /// <summary>
    /// A readable folder name: an ordering prefix such as <c>01_</c> is dropped and underscores become
    /// spaces, so <c>01_Formation_and_Governance</c> reads "Formation and Governance".
    /// </summary>
    public static string Label(string folder)
    {
        string trimmed = OrderingPrefix().Replace(folder, "");
        string label = (trimmed.Length > 0 ? trimmed : folder).Replace('_', ' ').Replace('-', ' ').Trim();
        if (label.Length == 0)
        {
            return folder;
        }

        // "OpenConquerClient" reads "OpenConquer Client": only the last lower-to-upper hump splits,
        // so product names keep their own casing.
        if (!label.Contains(' ') && !label.Contains('.'))
        {
            Match hump = LastHump().Match(label);
            if (hump.Success)
            {
                label = label[..(hump.Index + 1)] + " " + label[(hump.Index + 1)..];
            }
        }

        // All-lowercase names read as titles: "bradenton resale" becomes "Bradenton Resale".
        return label == label.ToLowerInvariant()
            ? string.Join(' ', label.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(word => char.ToUpperInvariant(word[0]) + word[1..]))
            : label;
    }

    private static readonly HashSet<string> GenericFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "docs", "doc", "documentation", "tests", "test", "tools", "content", "archive", "scripts", "assets",
        "samples", "examples", "ops", "build", "resources", "data", "misc", "other", "notes"
    };

    /// <summary>
    /// A generic child folder name gains its parent's distinguishing word, so two repositories'
    /// <c>docs</c> folders read "Client docs" and "Server docs" instead of colliding.
    /// </summary>
    public static string Qualify(string childLabel, string parentLabel)
    {
        if (!GenericFolders.Contains(childLabel))
        {
            return childLabel;
        }

        string word = parentLabel.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? parentLabel;
        return word + " " + childLabel.ToLowerInvariant();
    }

    [GeneratedRegex(@"[a-z](?=[A-Z][a-z])", RegexOptions.RightToLeft)]
    private static partial Regex LastHump();

    [GeneratedRegex(@"^\d{1,3}[_\- ]+(?=\D)")]
    private static partial Regex OrderingPrefix();
}
