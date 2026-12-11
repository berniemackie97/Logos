namespace Praxis.Application.Agents.Memory;

/// <summary>The bounded cursor over completed work that learning reviews, and what each review concluded.</summary>
public interface ILearningJournal
{
    string LearningReadiness(int dailyCalls, int dailyTokens);
    AgentLearningEpisode? ClaimLearning(int dailyCalls, int dailyTokens, DateTimeOffset? completedBefore = null);
    bool EvidenceCurrent(Guid runId);
    void FinishLearning(Guid runId, string outcome, Guid? skillRevision, int inputTokens, int outputTokens, string? model);
    IReadOnlyList<AgentLearningReceipt> LearningHistory(int limit);
}
