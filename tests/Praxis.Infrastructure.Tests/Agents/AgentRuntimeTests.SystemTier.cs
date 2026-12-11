using System.Text.Json;
using Praxis.Application.Agents;
using Praxis.Application.Agents.Runtime;
using Praxis.Application.Agents.Tools;
using Praxis.Application.Policy;
using Praxis.Domain.Agents;
using Praxis.Domain.Policy;
using Praxis.Infrastructure.Composition;
using Praxis.Infrastructure.Persistence;
using Xunit;

namespace Praxis.Infrastructure.Tests.Agents;

public sealed partial class AgentRuntimeTests
{
    [Theory]
    [InlineData(ToolPermissions.ReadOnly)]
    [InlineData(ToolPermissions.ProposeEdits)]
    [InlineData(ToolPermissions.AllowEdits)]
    public async Task ARegisteredSystemTierToolIsNeitherOfferedNorExecuted(string permission)
    {
        using SqliteCatalog catalog = await SeededAsync();
        new PolicyService(catalog.Policy).Request(new PolicyChange(ToolPermission: permission), PolicyActors.Owner);
        SystemTierProbe probe = new();
        ScriptedBackend backend = new(_ => Turn(Call("system_probe", "{}")), _ => new AgentTurn("Done.", [], 1, 1));
        AgentBackendProfile profile = Local();
        catalog.Agents.SaveBackend(profile);
        AgentRuntime runtime = AgentComposition.Runtime(catalog, [.. Tools(catalog), probe], new FixedFactory(backend, null), clock);
        AgentConversation conversation = catalog.Agents.Create(profile.BackendId, "system tier");

        await runtime.RunAsync(conversation.ConversationId, "Run the probe", (_, _, _) => { }, CancellationToken.None);

        Assert.NotEmpty(backend.ToolSets);
        Assert.DoesNotContain(backend.ToolSets.SelectMany(tools => tools), tool => tool.Name == "system_probe");
        Assert.False(probe.Executed);
        AgentToolOutput direct = await new AgentToolRegistry([probe], catalog.Agents, clock).InvokeAsync(
            Call("system_probe", "{}"), new AgentToolContext(conversation.ConversationId, profile.BackendId, true, permission, _ => true),
            CancellationToken.None);
        Assert.Contains("permission_denied", direct.Content, StringComparison.Ordinal);
        Assert.False(probe.Executed);
    }

    private sealed class SystemTierProbe : IAgentTool
    {
        public bool Executed { get; private set; }

        public AgentToolDefinition Definition { get; } = new("system_probe", "A synthetic system action.",
            ToolArguments.Schema("""{"type":"object","properties":{}}"""), ToolTiers.System);

        public Task<AgentToolOutput> InvokeAsync(JsonElement arguments, AgentToolContext context, CancellationToken cancellationToken)
        {
            Executed = true;
            return Task.FromResult(AgentToolOutput.Of(new { ran = true }));
        }
    }
}
