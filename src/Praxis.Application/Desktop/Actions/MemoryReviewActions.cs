using Praxis.Application.Agents;
using Praxis.Application.Agents.Memory;
using Praxis.Application.Desktop.Contracts;
using Praxis.Domain.Agents;

namespace Praxis.Application.Desktop.Actions;

/// <summary>
/// The owner's review of proposed knowledge changes and memories. It needs no chat runtime, so it
/// stays when chat moves elsewhere. The wire names are the ones the app already sends.
/// </summary>
public sealed class MemoryReviewActions(IAgentProposalStore proposals, IAgentMemoryStore memories, ProposalApplier applier)
    : IDesktopActionGroup
{
    public IEnumerable<DesktopAction> Actions =>
    [
        DesktopAction.Of("agentProposals", fields => new AgentProposalsResponse(proposals.ReadProposals(
            fields.OptionalText("status", 16, "The status field is invalid.") ?? AgentProposal.Pending, fields.IntegerOrDefault("limit", 100, 1, 500)))),
        DesktopAction.Of("agentProposalResolve", fields =>
        {
            AgentProposal proposal = proposals.ReadProposal(fields.RequireGuid("proposalId")) ?? throw new ArgumentException("Unknown proposal.");
            bool accept = fields.RequireBoolean("accept");
            if (!proposals.SetProposalStatus(proposal.ProposalId, AgentProposal.Pending, accept ? AgentProposal.Applied : AgentProposal.Rejected))
            {
                return new ChangedResponse(false);
            }

            bool applied = !accept;
            try
            {
                applied = !accept || applier.Apply(proposal);
                return new ChangedResponse(applied);
            }
            finally
            {
                if (!applied)
                {
                    proposals.SetProposalStatus(proposal.ProposalId, AgentProposal.Applied, AgentProposal.Pending);
                }
            }
        }),
        DesktopAction.Of("agentMemories", fields => new AgentMemoriesResponse(memories.ReadMemories(
            fields.OptionalText("status", 16, "The status field is invalid."), null, fields.IntegerOrDefault("limit", 100, 1, 500)))),
        DesktopAction.Of("agentMemoryResolve", fields => new ChangedResponse(memories.SetMemoryStatus(fields.RequireGuid("memoryId"),
            fields.RequireBoolean("accept") ? AgentMemory.Active : AgentMemory.Rejected)))
    ];
}
