namespace Praxis.Application.Integration;

public sealed record PairedCredential(Guid GrantId, string RenewalSecret);
