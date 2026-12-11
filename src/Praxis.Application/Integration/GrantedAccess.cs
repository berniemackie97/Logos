namespace Praxis.Application.Integration;

/// <summary>What an access token allowed when the request was admitted.</summary>
public sealed record GrantedAccess(Guid GrantId, long ScopeVersion, DateTimeOffset GrantExpiresUtc, IReadOnlySet<Guid> SourceIds);
