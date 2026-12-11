using Praxis.Domain.Agents;

namespace Praxis.Application.Agents;

/// <summary>Proposed knowledge changes awaiting a decision.</summary>
public interface IAgentProposalStore
{
    AgentProposal AddProposal(Guid? conversationId, string kind, string payloadJson, string rationale, string status);

    IReadOnlyList<AgentProposal> ReadProposals(string? status, int limit);

    AgentProposal? ReadProposal(Guid proposalId);

    bool SetProposalStatus(Guid proposalId, string expectedStatus, string status);
}
