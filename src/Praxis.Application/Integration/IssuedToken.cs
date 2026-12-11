namespace Praxis.Application.Integration;

public sealed record IssuedToken(Guid GrantId, string AccessToken, DateTimeOffset ExpiresUtc, string RenewalSecret);
