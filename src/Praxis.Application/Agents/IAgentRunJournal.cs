using Praxis.Application.Agents.Memory;
using Praxis.Domain.Agents;

namespace Praxis.Application.Agents;

/// <summary>Durable chat requests and run receipts over canonical conversations.</summary>
public interface IAgentRunJournal : ILearningJournal
{
    void Enqueue(Guid runId, Guid conversationId, string request, bool useTools, string kind);
    bool TryStart(Guid runId);
    AgentRunEvent AppendEvent(Guid runId, string kind, string? tool, string? detail);
    void Finish(Guid runId, string state, AgentReply? reply, string? error);
    AgentRunStatus? Status(Guid runId, int afterSequence);
    void RecoverInterrupted();
    void Suspend(Guid runId);
    IReadOnlyList<AgentWorkRequest> Pending(int limit);
    bool CancelPending(Guid runId);
    bool HasPending(Guid conversationId);
    bool HasActiveDream();
    bool RecentlyReviewed(Praxis.Domain.Knowledge.KnowledgeSnapshot snapshot);
    IReadOnlyList<AgentCommandHistory> CommandHistory(Guid conversationId, int limit);
}
