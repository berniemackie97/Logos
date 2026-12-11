using System.Text.RegularExpressions;
using Xunit;

namespace Praxis.Architecture.Tests;

/// <summary>
/// Freezes the dependency debt on the assistant platform being separated from Logos.
/// Retained knowledge code may not reference the platform at all, and no production file
/// may acquire a new dependency on a quarantined namespace. The baseline only shrinks.
/// </summary>
public sealed partial class QuarantineFenceTests
{
    // Namespaces owned by the assistant/agent platform that is being separated or retired.
    // "Praxis.Application.Agents" is the shared root; its retained sub-namespaces are exempted.
    private static readonly string[] PlatformNamespaces =
    [
        "Praxis.Application.Agents",
        "Praxis.Application.Agents.Runtime",
        "Praxis.Application.Agents.Capabilities",
        "Praxis.Infrastructure.Agents"
    ];

    // Model/provider management, owned by shared Praxis configuration rather than Logos.
    private static readonly string[] ModelManagementNamespaces = ["Praxis.Application.Models"];

    // Sub-namespaces of Praxis.Application.Agents that are not part of the quarantined
    // assistant platform. They remain subject to the Wave B inventory; this is not a
    // statement that every tool in them is retained.
    private static readonly string[] NonPlatformAgentNamespaces =
    [
        "Praxis.Application.Agents.Memory",
        "Praxis.Application.Agents.Skills",
        "Praxis.Application.Agents.Tools",
        "Praxis.Application.Agents.Data",
        "Praxis.Application.Agents.Compute"
    ];

    // Retained knowledge, memory, learning, skills and access areas. Desktop actions join this
    // list after slice B1 splits the retained protocol from the deprecated platform actions.
    private static readonly string[] RetainedAreas =
    [
        "Praxis.Application/Knowledge/",
        "Praxis.Application/Search/",
        "Praxis.Application/Intake/",
        "Praxis.Application/Sources/",
        "Praxis.Application/Processing/",
        "Praxis.Application/Enrichment/",
        "Praxis.Application/Verification/",
        "Praxis.Application/Originals/",
        "Praxis.Application/Collections/",
        "Praxis.Application/Projects/",
        "Praxis.Application/Media/",
        "Praxis.Application/Finance/",
        "Praxis.Application/Policy/",
        "Praxis.Application/Text/",
        "Praxis.Application/Documents/",
        "Praxis.Application/Understanding/",
        "Praxis.Application/Links/",
        "Praxis.Application/Agents/Memory/",
        "Praxis.Application/Agents/Skills/",
        "Praxis.Application/Agents/Tools/",
        "Praxis.Application/Agents/Data/",
        "Praxis.Infrastructure/Persistence/Knowledge/",
        "Praxis.Infrastructure/Persistence/Search/",
        "Praxis.Infrastructure/Persistence/Intake/",
        "Praxis.Infrastructure/Persistence/Sources/",
        "Praxis.Infrastructure/Persistence/Originals/",
        "Praxis.Infrastructure/Persistence/Verification/",
        "Praxis.Infrastructure/Persistence/Enrichment/",
        "Praxis.Infrastructure/Persistence/Collections/",
        "Praxis.Infrastructure/Persistence/Projects/",
        "Praxis.Infrastructure/Persistence/Finance/",
        "Praxis.Infrastructure/Persistence/Policy/",
        "Praxis.Infrastructure/Persistence/Text/",
        "Praxis.Infrastructure/Persistence/Recovery/",
        "Praxis.Infrastructure/Intake/",
        "Praxis.Infrastructure/Documents/",
        "Praxis.Infrastructure/Links/",
        "Praxis.Infrastructure/FileSystem/",
        "Praxis.Infrastructure/Security/"
    ];

    /// <summary>
    /// Existing dependencies on quarantined namespaces, frozen at Logos b435c8fa
    /// (2026-12-11). Every entry is debt to remove, never a licence to add more.
    /// Delete entries as files retire or their coupling is removed.
    /// </summary>
    private static readonly HashSet<string> FrozenQuarantinedDependencies = new(StringComparer.Ordinal)
    {
        "Praxis.Application/Agents/Memory/AgentLearningReviewer.cs",
        "Praxis.Application/Agents/Memory/ChatMemoryMaintenance.cs",
        "Praxis.Application/Agents/Tools/KnowledgeSearchTool.cs",
        "Praxis.Application/Desktop/Actions/AgentActions.cs",
        "Praxis.Application/Desktop/Actions/BrainWorkActions.cs",
        "Praxis.Application/Desktop/Actions/CapabilityActions.cs",
        "Praxis.Application/Desktop/Actions/ModelActions.cs",
        "Praxis.Application/Desktop/Actions/ModelSetupActions.cs",
        "Praxis.Application/Desktop/Actions/SearchActions.cs",
        "Praxis.Application/Desktop/Contracts/MachineResponse.cs",
        "Praxis.Application/Desktop/Contracts/ModelSetupResponse.cs",
        "Praxis.Application/Desktop/Contracts/ModelToolResponse.cs",
        "Praxis.Application/Enrichment/SemanticExtractionHandler.cs",
        "Praxis.Application/Search/KnowledgeRetriever.cs",
        "Praxis.Application/Search/SemanticIndexMaintenance.cs",
        "Praxis.Infrastructure/Composition/AgentComposition.cs",
        "Praxis.Infrastructure/Inference/ModelToolDetector.cs",
        "Praxis.Infrastructure/Links/WebVideoStudy.cs",
        "Praxis.Infrastructure/Persistence/Agents/SqliteAgentRecallJournal.cs",
        "Praxis.Infrastructure/Persistence/Agents/SqliteAgentRepository.cs",
        "Praxis.Infrastructure/Persistence/Agents/SqliteAgentRunJournal.Learning.cs",
        "Praxis.Infrastructure/Persistence/Agents/SqliteAgentRunJournal.cs",
        "Praxis.Infrastructure/Persistence/Agents/SqliteCapabilityJournal.cs",
        "Praxis.Infrastructure/Persistence/Models/SqliteModelProfileRepository.cs",
        "Praxis.Worker/Composition/WorkerServiceRegistration.cs",
        "Praxis.Worker/Desktop/DesktopStdioSession.cs",
        "Praxis.Worker/Hosting/AgentMaintenanceService.cs",
        "Praxis.Worker/Hosting/ChatMemoryService.cs",
        "Praxis.Worker/Hosting/ProjectUnderstandingService.cs",
        "Praxis.Worker/Hosting/SemanticIndexService.cs"
    };

    [Fact]
    public void RetainedKnowledgeCodeDoesNotReferenceTheAssistantPlatform() =>
        Assert.Empty(SourceTree.ProductionFiles()
            .Where(file => RetainedAreas.Any(area => file.Relative.StartsWith(area, StringComparison.Ordinal)))
            .Select(file => (file.Relative, Namespaces: QuarantinedUsings(file.Path, PlatformNamespaces).ToArray()))
            .Where(file => file.Namespaces.Length > 0)
            .Select(file => $"{file.Relative}: {string.Join(", ", file.Namespaces)}"));

    [Fact]
    public void NoNewDependencyOnQuarantinedNamespaces() =>
        Assert.Empty(SourceTree.ProductionFiles()
            .Where(file => !IsQuarantineFile(file.Relative))
            .Select(file => (file.Relative,
                Namespaces: QuarantinedUsings(file.Path, [.. PlatformNamespaces, .. ModelManagementNamespaces]).ToArray()))
            .Where(file => file.Namespaces.Length > 0 && !FrozenQuarantinedDependencies.Contains(file.Relative))
            .Select(file => $"{file.Relative}: {string.Join(", ", file.Namespaces)} (the frozen baseline may only shrink)"));

    private static IEnumerable<string> QuarantinedUsings(string path, IReadOnlyList<string> prefixes) =>
        UsingDirective().Matches(File.ReadAllText(path))
            .Select(match => match.Groups["ns"].Value)
            .Where(ns => !NonPlatformAgentNamespaces.Any(allowed => ns == allowed || ns.StartsWith(allowed + ".", StringComparison.Ordinal)))
            .Where(ns => prefixes.Any(prefix => ns == prefix || ns.StartsWith(prefix + ".", StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal);

    private static bool IsQuarantineFile(string relative) =>
        relative.StartsWith("Praxis.Application/Agents/Runtime/", StringComparison.Ordinal) ||
        relative.StartsWith("Praxis.Application/Agents/Capabilities/", StringComparison.Ordinal) ||
        relative.StartsWith("Praxis.Infrastructure/Agents/", StringComparison.Ordinal) ||
        relative.StartsWith("Praxis.Application/Models/", StringComparison.Ordinal) ||
        (relative.StartsWith("Praxis.Application/Agents/", StringComparison.Ordinal) &&
            relative.Count(character => character == '/') == 2);

    [GeneratedRegex(@"^using\s+(?:static\s+)?(?:\w+\s*=\s*)?(?<ns>Praxis[\w.]+)\s*;", RegexOptions.Multiline)]
    private static partial Regex UsingDirective();
}
