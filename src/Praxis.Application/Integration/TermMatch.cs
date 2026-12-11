namespace Praxis.Application.Integration;

/// <summary>How often one term occurs in one source's text, and the byte offset of its first occurrence.</summary>
public sealed record TermMatch(Guid SourceId, int Occurrences, int FirstOffset);
