using Praxis.Application.Agents.Memory;
using Praxis.Domain.Agents;

namespace Praxis.Application.Agents;

/// <summary>
/// Owner-private chat state: backend profiles, conversations and messages and the tool-call audit.
/// Memories, proposals and artifacts are retained knowledge with their own narrow stores.
/// </summary>
public interface IAgentConversationRepository : IAgentMemoryStore, IAgentProposalStore, IArtifactStore
{
    IReadOnlyList<AgentBackendProfile> ReadBackends();

    void SaveBackend(AgentBackendProfile profile);

    AgentConversation Create(string backendId, string title, string? model = null, string? effort = null,
        string contextPreset = AgentContextPreset.Balanced);

    AgentConversation? Read(Guid conversationId);

    AgentConversation SetModel(Guid conversationId, string model, string? effort);

    AgentConversation SetContext(Guid conversationId, string contextPreset);

    bool Rename(Guid conversationId, string title);

    bool Delete(Guid conversationId);

    IReadOnlyList<AgentConversation> List(int limit);

    IReadOnlyList<AgentMessage> ReadMessages(Guid conversationId);

    void Append(Guid conversationId, AgentMessage message);

    void AppendFinal(Guid conversationId, AgentMessage message) => Append(conversationId, message);

    void RecordToolCall(AgentToolCallRecord record);

    IReadOnlyList<AgentToolCallRecord> ReadToolCalls(Guid conversationId, int limit);
}
