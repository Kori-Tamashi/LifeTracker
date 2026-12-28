namespace LifeTracker.Journal.Contracts;

public sealed record PutBehaviorEvidenceCommand(Guid ProfileId, Guid CommandId, string IdempotencyKey,
    Guid? PatternId, int? ExpectedPatternRevision, string? Title, Guid MessageId, int ExpectedMessageRevision,
    Guid? ExtractionId, string Description, string Quote, DateOnly OccurredOn, Guid? EpisodeId,
    bool Occurred, bool Contradicts);
public sealed record BehaviorEvidenceReceipt(Guid CommandId, Guid PatternId, int Revision, Guid ExtractionId);
public sealed record BehaviorPatternSummary(Guid Id, string Title, int Revision, int EvidenceCount);
public sealed record BehaviorEvidenceRecord(Guid ExtractionId, Guid EpisodeId, Guid MessageId, int MessageRevision,
    int CurrentMessageRevision, string Description, string Quote, DateOnly OccurredOn, string Relation,
    bool Occurred, bool IsStale, string? ExclusionReason);
public sealed record BehaviorPatternAssessment(string Status, string Confidence, int IndependentEpisodes,
    int CalendarDays, bool HasContradictions);
public sealed record BehaviorPatternRecord(Guid Id, string Title, int Revision, BehaviorPatternAssessment Assessment,
    IReadOnlyList<BehaviorEvidenceRecord> Evidence);
public interface IPutBehaviorEvidence
{
    Task<BehaviorEvidenceReceipt> ExecuteAsync(PutBehaviorEvidenceCommand command, CancellationToken ct = default);
}
public interface IReadBehaviorPatterns
{
    Task<IReadOnlyList<BehaviorPatternSummary>> ListAsync(Guid profileId, CancellationToken ct = default);
    Task<BehaviorPatternRecord> GetAsync(Guid profileId, Guid patternId, CancellationToken ct = default);
}
public sealed class BehaviorPatternNotFoundException : Exception;
public sealed class BehaviorEvidenceConflictException : Exception;
