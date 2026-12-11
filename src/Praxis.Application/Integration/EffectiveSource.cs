namespace Praxis.Application.Integration;

/// <summary>One source a grant can currently see, with the identity of the text it would see.</summary>
public sealed record EffectiveSource(
    Guid SourceId, Guid ItemId, int Revision, string SourceDigest, string ProcessorKey, string TextDigest, string Title);
