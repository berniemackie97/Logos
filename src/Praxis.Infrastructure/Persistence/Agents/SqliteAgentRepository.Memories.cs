using Praxis.Domain.Agents;

namespace Praxis.Infrastructure.Persistence.Agents;

public sealed partial class SqliteAgentRepository
{
    // The legacy chat contract delegates to the retained store; it owns no second memory implementation.
    public AgentMemory? ReadMemory(Guid memoryId) => memories.ReadMemory(memoryId);

    public AgentMemory SaveOwnerCorrection(Guid conversationId, string statement, bool apply) =>
        memories.SaveOwnerCorrection(conversationId, statement, apply);

    public IReadOnlyList<AgentMemory> FindOwnerCorrections(string query, int limit) => memories.FindOwnerCorrections(query, limit);

    public AgentMemory AddMemory(Guid? conversationId, string text, string status) => memories.AddMemory(conversationId, text, status);

    public IReadOnlyList<AgentMemory> ReadMemories(string? status, string? search, int limit) => memories.ReadMemories(status, search, limit);

    public AgentMemory SaveNameCorrection(Guid conversationId, AgentNameCorrection correction, bool apply) =>
        memories.SaveNameCorrection(conversationId, correction, apply);

    public IReadOnlyList<AgentNameCorrection> ReadNameCorrections() => memories.ReadNameCorrections();

    public bool EditMemory(Guid memoryId, string? replacement) => memories.EditMemory(memoryId, replacement);

    public bool SetMemoryStatus(Guid memoryId, string status) => memories.SetMemoryStatus(memoryId, status);
}
