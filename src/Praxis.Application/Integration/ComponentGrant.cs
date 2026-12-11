namespace Praxis.Application.Integration;

/// <summary>A component grant as the owner sees it.</summary>
public sealed record ComponentGrant(Guid GrantId, DateTimeOffset ExpiresUtc, DateTimeOffset? RevokedUtc, IReadOnlyList<Guid> SourceIds);
