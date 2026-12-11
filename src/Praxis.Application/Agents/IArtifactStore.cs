using Praxis.Domain.Agents;

namespace Praxis.Application.Agents;

/// <summary>Records of the documents written into the artifacts folder.</summary>
public interface IArtifactStore
{
    void SaveArtifact(AgentArtifact artifact);

    AgentArtifact? ReadArtifact(Guid artifactId);

    IReadOnlyList<AgentArtifact> ReadArtifacts(int limit);
}
