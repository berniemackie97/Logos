using System.Text.Json;
using Praxis.Application.Agents;
using Praxis.Application.Desktop;
using Praxis.Application.Desktop.Actions;
using Praxis.Application.Desktop.Contracts;
using Praxis.Domain.Agents;
using Praxis.Infrastructure.Persistence;
using Praxis.Infrastructure.Tests.Support;
using Xunit;

namespace Praxis.Infrastructure.Tests.Desktop;

/// <summary>Memory and proposal review is retained access: it works with no chat backend or runtime.</summary>
public sealed class MemoryReviewActionsTests : IDisposable
{
    private readonly string root = Path.Combine(TestPaths.Temp, "praxis-review-" + Guid.NewGuid().ToString("N"));

    public MemoryReviewActionsTests()
    {
        Directory.CreateDirectory(root);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public async Task OwnerReviewsMemoriesThroughTheExistingWireNames()
    {
        using SqliteCatalog catalog = SqliteCatalog.Open(root);
        MemoryReviewActions review = new(catalog.Agents, catalog.Memories,
            new ProposalApplier(catalog.Knowledge, catalog.Policy, catalog.Memories));
        Assert.Equal(["agentProposals", "agentProposalResolve", "agentMemories", "agentMemoryResolve"],
            review.Actions.Select(action => action.Name));
        AgentMemory memory = catalog.Memories.AddMemory(null, "Prefers metric units.", AgentMemory.Proposed);

        await Run(review, "agentMemoryResolve", new { memoryId = memory.MemoryId.ToString("D"), accept = true });
        AgentMemoriesResponse listed = Assert.IsType<AgentMemoriesResponse>(
            await Run(review, "agentMemories", new { status = AgentMemory.Active }));

        Assert.Equal(memory.MemoryId, Assert.Single(listed.Memories).MemoryId);
    }

    private static Task<object> Run(IDesktopActionGroup group, string name, object fields)
    {
        JsonElement element = JsonSerializer.SerializeToElement(fields);
        return group.Actions.Single(action => action.Name == name)
            .ExecuteAsync(new DesktopRequestFields(element), CancellationToken.None);
    }
}
