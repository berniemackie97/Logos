namespace Praxis.Application.Integration;

/// <summary>A source the owner may add to a grant, as it is shown for confirmation.</summary>
public sealed record GrantableSource(Guid SourceId, string Title);
