namespace Praxis.Architecture.Tests.Quarantine;

/// <summary>A file's use of a quarantined type, written as one line of the baseline.</summary>
internal sealed record DependencyEdge(string File, string Type)
{
    public override string ToString() => $"{File} -> {Type}";
}
