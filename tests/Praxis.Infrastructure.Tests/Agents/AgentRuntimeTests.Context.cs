using System.Text;
using System.Text.Json;
using Praxis.Application.Agents;
using Praxis.Application.Agents.Runtime;
using Praxis.Domain.Agents;
using Praxis.Infrastructure.Composition;
using Praxis.Infrastructure.Persistence;
using Praxis.Infrastructure.Tests.Support;
using Xunit;

namespace Praxis.Infrastructure.Tests.Agents;

public sealed partial class AgentRuntimeTests
{
    [Fact]
    public async Task OversizedActiveToolTrafficGetsOneToolFreeTurnBeforeStopping()
    {
        using SqliteCatalog catalog = await SeededAsync();
        using MemoryStream original = new(Encoding.UTF8.GetBytes("# Evidence\n" + new string('a', 24_000)));
        Guid sourceId = (await catalog.Originals.CaptureFileAsync(
            Path.Combine(inbox, "large-evidence.md"), original, original.Length, "large-evidence.md")).SourceId;
        int nextOffset = 0;
        ScriptedBackend backend = new((_, _) => Task.FromResult(Turn(Call("knowledge_open",
            JsonSerializer.Serialize(new { sourceId, offset = nextOffset++ * 6_000 })))))
        {
            AllowToollessTurn = true
        };
        (AgentRuntime runtime, AgentConversation conversation) = Runtime(catalog, Local(), backend);

        List<string> events = [];
        AgentReply reply = await runtime.RunAsync(conversation.ConversationId, "Read the evidence",
            (kind, _, _) => events.Add(kind), CancellationToken.None,
            new AgentRunLimits(MaximumSteps: 8, CompactAfterCharacters: 9_000));

        Assert.Equal(AgentReply.NoProgress, reply.StopReason);
        Assert.Equal(3, backend.SystemPrompts.Count);
        Assert.Equal(0, backend.ToolCounts[^1]);
        Assert.Equal(2, reply.ToolCalls.Count);
        Assert.Contains("progress_limited", events);
        Assert.Equal(2_700, reply.InputTokens);
        IReadOnlyList<AgentMessage> saved = catalog.Agents.ReadMessages(conversation.ConversationId);
        Assert.Equal(reply.Text, saved[^1].Content);
        Assert.Empty(saved[^1].Citations);
        Assert.Equal(2, saved.Count(message => message.Role == AgentRoles.Tool));
    }

    [Fact]
    public async Task CompactSearchAndLargeSourceReadReachAnAnswerTurn()
    {
        using SqliteCatalog catalog = await SeededAsync();
        using MemoryStream original = new(Encoding.UTF8.GetBytes("# Lease guide\\n" + new string('a', 24_000)));
        Guid sourceId = (await catalog.Originals.CaptureFileAsync(
            Path.Combine(inbox, "lease-guide.md"), original, original.Length, "lease-guide.md")).SourceId;
        ScriptedBackend backend = new(
            _ => Turn(Call("knowledge_search", """{"query":"lease","limit":25,"detail":"full"}""")),
            _ => Turn(Call("knowledge_open", JsonSerializer.Serialize(new { sourceId }))),
            transcript =>
            {
                AgentMessage[] toolMessages = transcript.Where(message => message.Role == AgentRoles.Tool).ToArray();
                Assert.Equal(2, toolMessages.Length);
                using JsonDocument search = JsonDocument.Parse(toolMessages[0].Content);
                using JsonDocument opened = JsonDocument.Parse(toolMessages[1].Content);
                int resultCount = search.RootElement.GetProperty("result").GetProperty("results").GetArrayLength();
                Assert.InRange(resultCount, 1, 4);
                JsonElement evidence = opened.RootElement.GetProperty("result");
                Assert.Equal(2_000, evidence.GetProperty("text").GetString()!.Length);
                Assert.Equal(2_000, evidence.GetProperty("nextOffset").GetInt32());
                int citation = opened.RootElement.GetProperty("citations")[0].GetProperty("n").GetInt32();
                return new AgentTurn($"The lease guide contains source text [{citation}].", [], 10, 5);
            });
        (AgentRuntime runtime, AgentConversation conversation) = Runtime(catalog, Local(), backend);
        catalog.Agents.SetContext(conversation.ConversationId, AgentContextPreset.Compact);

        AgentReply reply = await runtime.RunAsync(conversation.ConversationId, "Find and read my lease guide",
            (_, _, _) => { }, CancellationToken.None);

        Assert.Equal(AgentReply.Completed, reply.StopReason);
        Assert.True(reply.Check.Clean);
        Assert.Equal(3, backend.SystemPrompts.Count);
        Assert.Equal(2, reply.ToolCalls.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CliHistoryIsBoundedByCompleteTurnsAndReportsOmissions(bool withSummary)
    {
        using SqliteCatalog catalog = SqliteCatalog.Open(root, clock);
        AgentBackendProfile cli = new("codex", AgentBackendKinds.Codex, null, "gpt-6", null, TestPaths.Executable, true);
        catalog.Agents.SaveBackend(cli);
        AgentConversation conversation = catalog.Agents.Create(cli.BackendId, "long chat");
        if (withSummary)
        {
            catalog.Agents.Append(conversation.ConversationId, new AgentMessage(AgentRoles.Summary, "Verified earlier summary.", [], null, []));
        }

        for (int index = 0; index < 8; index++)
        {
            catalog.Agents.Append(conversation.ConversationId, AgentMessage.FromUser($"turn-{index}: " + new string('q', 75)));
            catalog.Agents.Append(conversation.ConversationId, AgentMessage.FromAssistant("Answer: " + new string('a', 75), []));
        }

        AgentMessage[]? delivered = null;
        SessionBackend session = new(_ => Task.FromResult(new AgentTurn("Current reply", [], 0, 0)),
            messages => delivered = messages.ToArray());
        AgentRuntime runtime = AgentComposition.Runtime(catalog, Tools(catalog), new FixedFactory(null, session), clock);
        List<string> events = [];
        AgentReply reply = await runtime.RunAsync(conversation.ConversationId, "The current owner request.",
            (kind, _, _) => events.Add(kind), CancellationToken.None, new AgentRunLimits(CompactAfterCharacters: 520));

        Assert.NotNull(delivered);
        Assert.Equal("The current owner request.", delivered[^1].Content);
        Assert.True(reply.OmittedMessages > 0);
        Assert.Contains("context_limited", events);
        Assert.DoesNotContain(delivered, message => message.Content.StartsWith("turn-0:", StringComparison.Ordinal));
        Assert.Equal(withSummary, delivered[0].Role == AgentRoles.Summary);
        Assert.True(delivered.Sum(message => message.Content.Length == 0 ? 0 : message.Content.Length + 64) <= 520);
        Assert.Equal(reply.OmittedMessages, catalog.Agents.ReadMessages(conversation.ConversationId)
            .Count(message => message.Role != AgentRoles.Tool && message.Content.Length > 0) -
            delivered.Count(message => message.Role != AgentRoles.Tool && message.Content.Length > 0) - 1);
        Assert.Equal("Current reply", catalog.Agents.ReadMessages(conversation.ConversationId)[^1].Content);
    }

    [Fact]
    public async Task CliContextRetainsToolCallTurnAsOneUnitAndDoesNotTrimShortHistory()
    {
        using SqliteCatalog catalog = SqliteCatalog.Open(root, clock);
        AgentBackendProfile cli = new("claude-code", AgentBackendKinds.ClaudeCode, null, "sonnet", null, TestPaths.Executable, true);
        catalog.Agents.SaveBackend(cli);
        AgentConversation conversation = catalog.Agents.Create(cli.BackendId, "tool chat");
        AgentToolCall call = new("call1", "knowledge_search", """{"query":"lease"}""");
        catalog.Agents.Append(conversation.ConversationId, AgentMessage.FromUser("Find my lease"));
        catalog.Agents.Append(conversation.ConversationId, AgentMessage.FromAssistant("", [call]));
        catalog.Agents.Append(conversation.ConversationId, AgentMessage.FromTool("call1", """{"matches":1}""", []));
        catalog.Agents.Append(conversation.ConversationId, AgentMessage.FromAssistant("Found one document.", []));

        AgentMessage[]? delivered = null;
        SessionBackend session = new(_ => Task.FromResult(new AgentTurn("Here it is.", [], 0, 0)),
            messages => delivered = messages.ToArray());
        AgentRuntime runtime = AgentComposition.Runtime(catalog, Tools(catalog), new FixedFactory(null, session), clock);
        AgentReply reply = await runtime.RunAsync(conversation.ConversationId, "Open the document",
            (_, _, _) => { }, CancellationToken.None, new AgentRunLimits(CompactAfterCharacters: 480));

        Assert.NotNull(delivered);
        Assert.Equal([AgentRoles.User, AgentRoles.Assistant, AgentRoles.Tool, AgentRoles.Assistant, AgentRoles.User],
            delivered.Select(message => message.Role));
        Assert.Equal(0, reply.OmittedMessages);
    }
}
