namespace Praxis.Application.Processing;

/// <summary>
/// Read-only admission signal for retained background processing. Includes admitted chat and
/// Dream work for its whole lifetime, including tools and persistence, not just model calls.
/// It cannot start, cancel or restore work and exposes no conversations or credentials.
/// </summary>
public interface IRunActivity
{
    bool HasActiveRuns { get; }
}
