using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Praxis.Application.Agents;
using Praxis.Application.Agents.Memory;
using Praxis.Application.Agents.Runtime;
using Praxis.Application.Agents.Tools;
using Praxis.Application.Inference;
using Praxis.Application.Policy;
using Praxis.Application.Processing;
using Praxis.Application.Projects;
using Praxis.Application.Search;
using Praxis.Application.Verification;
using Praxis.Domain.Agents;
using Praxis.Domain.Models;
using Praxis.Domain.Policy;
using Praxis.Domain.Projects;
using Praxis.Domain.Verification;
using Praxis.Infrastructure.Composition;
using Praxis.Infrastructure.FileSystem;
using Praxis.Infrastructure.Persistence;
using Praxis.Worker.Composition;
using Praxis.Worker.Hosting;
using Xunit;

namespace Praxis.Worker.Tests;

public sealed class BackgroundAdmissionTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "logos-background-" + Guid.NewGuid().ToString("N"));
    private readonly NoInference inference = new();
    private readonly TimeProvider clock = TimeProvider.System;

    public BackgroundAdmissionTests()
    {
        PrivateDirectory.Create(root);
        PrivateDirectory.Create(Path.Combine(root, "catalog"));
        PrivateDirectory.Create(Path.Combine(root, "inbox"));
    }

    [Fact]
    public async Task CompositionAliasesTheExistingCoordinatorRatherThanCreatingAnotherActivitySource()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddPraxisWorker(new WorkerOptions(Path.Combine(root, "catalog"), [Path.Combine(root, "inbox")], new HashSet<string>(), true));
        services.AddSingleton<IAgentBackendFactory>(inference);
        services.AddSingleton<IVerifierModelFactory>(inference);
        await using ServiceProvider provider = services.BuildServiceProvider();
        Assert.Same(provider.GetRequiredService<AgentRunCoordinator>(), provider.GetRequiredService<IRunActivity>());
        Assert.Equal(0, inference.Calls);
    }

    [Fact]
    public async Task RecapSkipsItsStoreWhileARunIsActiveAndResumesWithoutAChatRuntime()
    {
        using SqliteCatalog catalog = Open();
        ChatStore probe = new();
        Notes notes = new();
        Activity activity = new() { HasActiveRuns = true };
        ChatMemoryMaintenance recap = new(probe, notes, catalog.Models, inference, new PolicyService(catalog.Policy), catalog.Verification);
        using ChatMemoryService service = new(recap, NullLogger<ChatMemoryService>.Instance, activity, clock);
        await service.RunPassAsync(default);
        Assert.Equal(0, probe.Reads);
        activity.HasActiveRuns = false;
        await service.RunPassAsync(default);
        Assert.Equal(1, probe.Reads);
        Assert.Equal(0, notes.Calls);
        Assert.Equal(0, inference.Calls);
    }

    [Fact]
    public async Task SemanticAdmissionStillRequiresNoActiveRunAndNoActiveModelCall()
    {
        using SqliteCatalog catalog = Open();
        Profiles profiles = new();
        Activity activity = new() { HasActiveRuns = true };
        ModelActivity models = new();
        SemanticIndexMaintenance maintenance = new(catalog.Embeddings, profiles, inference, clock);
        using SemanticIndexService service = new(maintenance, activity, models, clock, NullLogger<SemanticIndexService>.Instance);
        await service.RunPassAsync(default);
        Assert.Equal(0, profiles.Reads);
        activity.HasActiveRuns = false;
        using (models.Begin(new ActiveModelCall("fixture", "fixture", "fixture", "fixture", null, clock.GetUtcNow())))
        {
            await service.RunPassAsync(default);
            Assert.Equal(0, profiles.Reads);
        }
        await service.RunPassAsync(default);
        Assert.Equal(1, profiles.Reads);
        Assert.Equal(0, inference.Calls);
    }

    [Fact]
    public async Task ProjectDetectionStillWaitsForActiveRunsAndResumesIndependently()
    {
        using SqliteCatalog catalog = Open();
        Projects projects = new();
        Activity activity = new() { HasActiveRuns = true };
        ProjectUnderstander understander = new(projects, catalog.Text, CatalogProcessing.Ladder(catalog, inference, clock), catalog.Policy, clock);
        using ProjectUnderstandingService service = new(understander, NullLogger<ProjectUnderstandingService>.Instance, clock, activity);
        await service.RunPassAsync(default);
        Assert.Equal(0, projects.Reads);
        activity.HasActiveRuns = false;
        await service.RunPassAsync(default);
        Assert.Equal(1, projects.Reads);
        Assert.Equal(0, inference.Calls);
    }

    [Fact]
    public async Task LearningWaitsForRunAndModelActivityWithoutClaimingOrSpendingAnAttempt()
    {
        using SqliteCatalog catalog = Open();
        catalog.Policy.ApplyChange(new PolicyChange(ToolPermission: ToolPermissions.ProposeEdits), PolicyActors.Owner);
        catalog.Models.Save(new ModelProfile(ModelProfile.LocalEnrichment, "ollama", "http://127.0.0.1:11434", "fixture", 4096, true));
        LearningJournal journal = new();
        ModelActivity models = new();
        AgentLearningReviewer learning = new(journal, catalog.Settings, catalog.Models, catalog.Verification, inference,
            AgentComposition.Skills(catalog), new PolicyService(catalog.Policy), clock, models);
        learning.Configure(new LearningSettings(LearningSettings.Idle));
        AgentRunCoordinator runs = new(AgentComposition.Runtime(catalog, [], inference, clock), clock, catalog.AgentRuns);
        Activity signal = new() { HasActiveRuns = true };
        using AgentMaintenanceService service = new(runs, signal, learning, catalog.Settings, catalog.Agents, catalog.Reconsolidation,
            models, clock, NullLogger<AgentMaintenanceService>.Instance);
        await service.RunPassAsync(default);
        Assert.Equal(0, journal.Claims);
        signal.HasActiveRuns = false;
        using (models.Begin(new ActiveModelCall("fixture", "fixture", "fixture", "fixture", null, clock.GetUtcNow())))
        {
            await service.RunPassAsync(default);
            Assert.Equal(0, journal.Claims);
        }
        await service.RunPassAsync(default);
        Assert.Equal(1, journal.Claims);
        Assert.Equal(0, inference.Calls);
    }

    [Fact]
    public async Task PendingDreamResumesBeforeLearningAndShutdownLeavesItRecoverable()
    {
        using SqliteCatalog catalog = Open();
        catalog.Policy.ApplyChange(new PolicyChange(ToolPermission: ToolPermissions.ProposeEdits), PolicyActors.Owner);
        catalog.Models.Save(new ModelProfile(ModelProfile.LocalEnrichment, "ollama", "http://127.0.0.1:11434", "fixture", 4096, true));
        catalog.Agents.SaveBackend(new AgentBackendProfile("ollama", AgentBackendKinds.OpenAiCompatible,
            "http://127.0.0.1:11434/v1", "fixture", null, null, true));
        Guid conversation = catalog.Agents.Create("ollama", "Synthetic Dream").ConversationId;
        Guid dream = Guid.NewGuid();
        catalog.AgentRuns.Enqueue(dream, conversation, "/dream inspect aliases", true, "dream");
        LearningJournal journal = new();
        ModelActivity models = new();
        AgentLearningReviewer learning = new(journal, catalog.Settings, catalog.Models, catalog.Verification, inference,
            AgentComposition.Skills(catalog), new PolicyService(catalog.Policy), clock, models);
        learning.Configure(new LearningSettings(LearningSettings.Idle));
        BlockingBackend backend = new();
        AgentRunCoordinator runs = new(AgentComposition.Runtime(catalog,
            [new KnowledgeProposeTool(catalog.Agents, catalog.Memories, new ProposalApplier(catalog.Knowledge, catalog.Policy, catalog.Memories))], backend, clock), clock, catalog.AgentRuns);
        IRunActivity activity = runs;
        using AgentMaintenanceService service = new(runs, activity, learning, catalog.Settings, catalog.Agents, catalog.Reconsolidation,
            models, clock, NullLogger<AgentMaintenanceService>.Instance);
        Assert.False(activity.HasActiveRuns); // Queued work is resumed by the existing coordinator, not the read-only signal.
        try
        {
            await service.RunPassAsync(default);
            await backend.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(activity.HasActiveRuns);
            Assert.Equal(0, journal.Claims);
            await service.RunPassAsync(default);
            Assert.Equal(0, journal.Claims);
        }
        finally
        {
            await runs.StopAsync();
        }
        Assert.False(activity.HasActiveRuns);
        Assert.Equal(dream, Assert.Single(catalog.AgentRuns.Pending(10)).RunId);
        Assert.Equal(0, inference.Calls);
    }

    private SqliteCatalog Open() => SqliteCatalog.Open(Path.Combine(root, "catalog"));
    public void Dispose() => Directory.Delete(root, recursive: true);

    private sealed class Activity : IRunActivity
    {
        public bool HasActiveRuns { get; set; }
    }

    private sealed class Profiles : IModelProfileRepository
    {
        public int Reads { get; private set; }
        public ModelProfile? Get(string role) { Reads++; return null; }
        public ModelProfile Save(ModelProfile profile) => throw new NotSupportedException();
    }

    private sealed class Projects : IProjectRepository
    {
        public int Reads { get; private set; }
        public IReadOnlyList<ProjectSource> ReadActiveSources(int limit) { Reads++; return []; }
        public IReadOnlyList<ProjectSource> ReadCurrentMembers(IReadOnlyList<ProjectSource> expected) => throw new NotSupportedException();
        public ProjectUnderstanding? Read(string projectId) => throw new NotSupportedException();
        public IReadOnlyList<ProjectUnderstanding> List() => throw new NotSupportedException();
        public void Save(ProjectUnderstanding project) => throw new NotSupportedException();
        public int RemoveExcept(IReadOnlyCollection<string> projectIds) => 0;
    }

    private sealed class ChatStore : IChatMemoryStore
    {
        public int Reads { get; private set; }
        public ChatMemoryWork? Next() { Reads++; return null; }
        public bool IsPending(ChatMemoryWork work) => throw new NotSupportedException();
        public bool SaveRecap(ChatMemoryWork work, string recap) => throw new NotSupportedException();
        public void Retry(ChatMemoryWork work) => throw new NotSupportedException();
        public string? ReadRecap(Guid conversationId) => throw new NotSupportedException();
        public IReadOnlyList<ChatMemoryMatch> Search(string query, Guid? excludeConversationId, int limit) => throw new NotSupportedException();
        public string? ReadName() => throw new NotSupportedException();
        public void SaveName(string name) => throw new NotSupportedException();
    }

    private sealed class LearningJournal : ILearningJournal
    {
        public int Claims { get; private set; }
        public string LearningReadiness(int dailyCalls, int dailyTokens) => throw new NotSupportedException();
        public AgentLearningEpisode? ClaimLearning(int dailyCalls, int dailyTokens, DateTimeOffset? completedBefore = null) { Claims++; return null; }
        public bool EvidenceCurrent(Guid runId) => throw new NotSupportedException();
        public void FinishLearning(Guid runId, string outcome, Guid? skillRevision, int inputTokens, int outputTokens, string? model) => throw new NotSupportedException();
        public IReadOnlyList<AgentLearningReceipt> LearningHistory(int limit) => throw new NotSupportedException();
    }

    private sealed class Notes : IChatMemoryNotes
    {
        internal int Calls { get; private set; }
        private Exception Unexpected() { Calls++; return new InvalidOperationException("No notes may be read without pending recap work."); }
        public IReadOnlyList<ChatMemoryNote> Find(string query, CancellationToken cancellationToken) => throw Unexpected();
        public ChatMemoryNote Open(Guid sourceId, CancellationToken cancellationToken) => throw Unexpected();
        public Task<bool> ReplaceAsync(ChatMemoryNote current, string markdown, CancellationToken cancellationToken) => throw Unexpected();
    }

    private sealed class BlockingBackend : IAgentBackendFactory, IAgentBackend
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IAgentBackend? CreateTurnBackend(AgentBackendProfile profile) => this;
        public ISessionAgentBackend? CreateSessionBackend(AgentBackendProfile profile) => null;
        public ValueTask<bool> SupportsToolsAsync(CancellationToken cancellationToken) => ValueTask.FromResult(true);
        public async Task<AgentTurn> CompleteAsync(string systemPrompt, IReadOnlyList<AgentMessage> transcript,
            IReadOnlyList<AgentToolDefinition> tools, CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new AgentTurn("Synthetic reply", [], 0, 0);
        }
    }

    private sealed class NoInference : IChatModelConnector, IEmbeddingModelConnector, IVerifierModelFactory, IAgentBackendFactory
    {
        public int Calls { get; private set; }
        private Exception Unexpected() { Calls++; return new InvalidOperationException("No model, credentials or external runtime may be contacted by this fixture."); }
        ModelConnection IChatModelConnector.Connect(ModelProfile profile) => throw Unexpected();
        EmbeddingModelConnection IEmbeddingModelConnector.Connect(ModelProfile profile, TimeSpan? requestTimeout) => throw Unexpected();
        public ModelConnection Create(VerificationProvider provider) => throw Unexpected();
        public IReadOnlyDictionary<string, string> DiscoverExecutables() => throw Unexpected();
        public IAgentBackend? CreateTurnBackend(AgentBackendProfile profile) => throw Unexpected();
        public ISessionAgentBackend? CreateSessionBackend(AgentBackendProfile profile) => throw Unexpected();
    }
}
