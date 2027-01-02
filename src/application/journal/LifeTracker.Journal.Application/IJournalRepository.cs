using LifeTracker.Journal.Domain;

namespace LifeTracker.Journal.Application;

/// <summary>Conversation snapshots and versioned message/extraction history.
/// Source evidence must resolve to a current owner message in the same profile/conversation.</summary>
public interface IJournalRepository : IJournalReplyRepository
{
    Task SaveConversationAsync(Conversation conversation, CancellationToken ct = default);
    Task AppendMessageAsync(JournalMessage message, CancellationToken ct = default);
    Task SaveProposalAsync(ExtractionRevision proposal, CancellationToken ct = default);
    Task<IReadOnlyList<JournalMessage>> ReadMessagesAsync(Guid profileId, Guid conversationId, CancellationToken ct = default);
    Task<IReadOnlyList<JournalMessage>> ReadMessageHistoryAsync(Guid profileId, Guid messageId, CancellationToken ct = default);
    Task<IReadOnlyList<ExtractionRevision>> ReadHistoryAsync(Guid profileId, Guid extractionId, CancellationToken ct = default);
    Task<IReadOnlyList<ExtractionRevision>> ReadMemoryAsync(Guid profileId, Guid conversationId, CancellationToken ct = default);
}

public interface IJournalReplyRepository
{
    Task<long> ReadMemoryEpochAsync(Guid profileId, CancellationToken ct = default);
    Task<JournalMessage?> FindCurrentReplyAsync(Guid profileId, Guid ownerMessageId, int ownerRevision, CancellationToken ct = default);
    Task<JournalMessage?> AppendReplyAsync(JournalMessage reply, Guid ownerMessageId, int ownerRevision, IReadOnlyList<JournalSearchHit> memory, long expectedMemoryEpoch, CancellationToken ct = default);
    Task<IReadOnlyList<JournalSearchHit>> SearchMemoryAsync(Guid profileId, string query, Guid? personId = null, CancellationToken ct = default);
}

public sealed record JournalSearchHit(Guid ExtractionId, int Revision, ExtractionCandidate Candidate)
{
    /// <summary>The validated message snapshot; its speaker is distinct from the candidate subject.</summary>
    public JournalMessage? Source { get; init; }
}

public interface IJournalMemoryEncoder
{
    Task<IReadOnlyList<float[]>> EncodeAsync(IReadOnlyList<string> texts, CancellationToken ct);
}
