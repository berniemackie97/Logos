using Praxis.Infrastructure.FileSystem;

namespace Praxis.Infrastructure.Tests.Support;

/// <summary>
/// The system temporary folder in canonical form (on macOS <c>/private/var/...</c> rather than
/// the <c>/var/...</c> link), matching how intake records source locators.
/// </summary>
internal static class TestPaths
{
    internal static readonly string Temp = FileSystemPaths.Canonicalize(Path.GetTempPath());

    /// <summary>An absolute path to a real executable, valid on every platform, for CLI backend profiles.</summary>
    internal static readonly string Executable = Environment.ProcessPath!;
}
