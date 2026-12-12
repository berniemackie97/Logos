using Praxis.Application.Agents;
using Praxis.Application.Agents.Memory;
using Praxis.Domain.Agents;
using Praxis.Infrastructure.FileSystem;
using Praxis.Infrastructure.Persistence;
using Praxis.Infrastructure.Persistence.Recovery;
using Praxis.Infrastructure.Tests.Support;
using Xunit;

namespace Praxis.Infrastructure.Tests.Agents;

public sealed class AgentMemoryStoreTests : IDisposable
{
    private readonly string root = Path.Combine(TestPaths.Temp, "logos-synthetic-memory-store-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero));
    private string Live => Path.Combine(root, "synthetic");

    public AgentMemoryStoreTests()
    {
        PrivateDirectory.Create(root);
        PrivateDirectory.Create(Live);
    }

    [Fact]
    public void RetainedMemoryNeedsNoChatConfigurationAndLegacyCallsUseTheSameRecords()
    {
        using SqliteCatalog catalog = SqliteCatalog.Open(Live, clock);
        IAgentMemoryStore memories = catalog.Memories;
        Assert.False(typeof(IAgentConversationRepository).IsAssignableFrom(memories.GetType()));
        Assert.Empty(catalog.Agents.ReadBackends());
        Assert.Empty(catalog.Agents.List(10));
        AgentMemory proposed = memories.AddMemory(null, "Synthetic preference: metric units.", AgentMemory.Proposed);
        Assert.Equal(proposed, catalog.Agents.ReadMemory(proposed.MemoryId));
        Assert.True(memories.SetMemoryStatus(proposed.MemoryId, AgentMemory.Active));
        Assert.False(catalog.Agents.SetMemoryStatus(proposed.MemoryId, AgentMemory.Rejected));
        Assert.Equal(AgentMemory.Active, catalog.Agents.ReadMemory(proposed.MemoryId)?.Status);
        Assert.True(catalog.Agents.EditMemory(proposed.MemoryId, "Synthetic preference: Celsius."));
        Assert.Equal("Synthetic preference: Celsius.", memories.ReadMemory(proposed.MemoryId)?.Text);
        AgentMemory other = catalog.Agents.AddMemory(null, "Another synthetic preference.", AgentMemory.Active);
        Assert.False(memories.EditMemory(other.MemoryId, "Synthetic preference: Celsius."));
        Assert.Equal(proposed.MemoryId, Assert.Single(memories.ReadMemories(AgentMemory.Active, "Celsius", 10)).MemoryId);
        Assert.True(memories.EditMemory(proposed.MemoryId, null));
        Assert.Null(catalog.Agents.ReadMemory(proposed.MemoryId));
        Assert.Empty(catalog.Agents.ReadBackends());
        Assert.Empty(catalog.Agents.List(10));
    }

    [Fact]
    public async Task CorrectionsAndConversationLinksKeepTheirExistingDeletionAndRecoverySemantics()
    {
        const string exact = "Synthetic café 東京 owner correction: preserve this exact statement rather than a paraphrase.";
        Guid conversation, statement, oldName, newName;
        string snapshot = Path.Combine(root, "snapshot"), restoredRoot = Path.Combine(root, "fresh-disposable");
        using (SqliteCatalog catalog = SqliteCatalog.Open(Live, clock))
        {
            catalog.Agents.SaveBackend(new AgentBackendProfile("synthetic", AgentBackendKinds.OpenAiCompatible,
                "http://127.0.0.1:11434/v1", "synthetic-model", null, null, true));
            conversation = catalog.Agents.Create("synthetic", "Synthetic provenance").ConversationId;
            statement = catalog.Memories.SaveOwnerCorrection(conversation, exact, true).MemoryId;
            Assert.Equal(statement, catalog.Agents.SaveOwnerCorrection(conversation, exact, false).MemoryId);
            oldName = catalog.Agents.SaveNameCorrection(conversation, new AgentNameCorrection("Synthetic Old", "Synthetic First", false), true).MemoryId;
            newName = catalog.Memories.SaveNameCorrection(conversation, new AgentNameCorrection("Synthetic Old", "Synthetic Current", false), false).MemoryId;
            Assert.True(catalog.Agents.SetMemoryStatus(newName, AgentMemory.Active));
            Assert.Equal(AgentMemory.Rejected, catalog.Memories.ReadMemory(oldName)?.Status);
            Assert.Equal("Synthetic Current", Assert.Single(catalog.Agents.ReadNameCorrections()).Current);
            Assert.False(catalog.Memories.EditMemory(newName, "A raw edit cannot change a structured correction."));
            await catalog.Recovery.BackupAsync(snapshot, 20_000_000);

            Assert.True(catalog.Agents.Delete(conversation));
            Assert.Equal(exact, catalog.Memories.ReadMemory(statement)?.OwnerStatement);
            Assert.Null(catalog.Memories.ReadMemory(statement)?.ConversationId);
            Assert.Null(catalog.Memories.ReadMemory(newName)?.ConversationId);
            Assert.Equal(statement, Assert.Single(catalog.Memories.FindOwnerCorrections("synthetic correction", 3)).MemoryId);
        }

        await CatalogSnapshots.VerifyAsync(snapshot, 20_000_000);
        await CatalogSnapshots.RestoreAsync(snapshot, restoredRoot, 20_000_000);
        using SqliteCatalog restored = SqliteCatalog.Open(restoredRoot, clock);
        Assert.Equal(42, restored.SchemaVersion);
        Assert.Equal(exact, restored.Memories.ReadMemory(statement)?.OwnerStatement);
        Assert.Equal(conversation, restored.Memories.ReadMemory(statement)?.ConversationId);
        Assert.Equal(AgentMemory.Rejected, restored.Agents.ReadMemory(oldName)?.Status);
        Assert.Equal(AgentMemory.Active, restored.Memories.ReadMemory(newName)?.Status);
        AgentNameCorrection correction = Assert.Single(restored.Memories.ReadNameCorrections());
        Assert.Equal(new AgentNameCorrection("Synthetic Old", "Synthetic Current", false), correction);
        Assert.Equal([correction], restored.Agents.ReadNameCorrections());
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
