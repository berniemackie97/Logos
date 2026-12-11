namespace Praxis.Application.Integration;

/// <summary>Grant or catalog state could not be read or written, so the request must be denied.</summary>
public sealed class IntegrationStoreException(Exception inner) : Exception("Integration state is unavailable.", inner);
