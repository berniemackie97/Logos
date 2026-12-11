namespace Praxis.Application.Integration;

/// <summary>Whether access admitted earlier still holds when the response is about to be sent.</summary>
public enum GrantStanding
{
    Current,
    Ended,
    ScopeChanged
}
