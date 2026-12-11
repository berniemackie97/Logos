namespace Praxis.Architecture.Tests.Quarantine;

/// <summary>One project's C# sources, with repository-relative paths, and the projects it references.</summary>
internal sealed record SourceProject(
    string Name,
    IReadOnlyList<(string Path, string Text)> Files,
    IReadOnlyList<string> References,
    bool IsWeb = false);
