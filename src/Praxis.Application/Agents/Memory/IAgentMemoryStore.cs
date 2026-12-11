using Praxis.Domain.Agents;

namespace Praxis.Application.Agents.Memory;

/// <summary>Remembered statements and corrections the owner can review.</summary>
public interface IAgentMemoryStore
{
    AgentMemory? ReadMemory(Guid memoryId) => null;

    AgentMemory SaveOwnerCorrection(Guid conversationId, string statement, bool apply) => throw new NotSupportedException();

    IReadOnlyList<AgentMemory> FindOwnerCorrections(string query, int limit) => [];

    AgentMemory AddMemory(Guid? conversationId, string text, string status);

    IReadOnlyList<AgentMemory> ReadMemories(string? status, string? search, int limit);

    AgentMemory SaveNameCorrection(Guid conversationId, AgentNameCorrection correction, bool apply) =>
        throw new NotSupportedException("Name corrections are not supported by this store.");

    IReadOnlyList<AgentNameCorrection> ReadNameCorrections() => [];

    bool EditMemory(Guid memoryId, string? replacement) => false;

    bool SetMemoryStatus(Guid memoryId, string status);
}
