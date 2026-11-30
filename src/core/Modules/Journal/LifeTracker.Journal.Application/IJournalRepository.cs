using LifeTracker.Journal.Domain;

namespace LifeTracker.Journal.Application;

/// <summary>Initial immutable conversations/messages and versioned extraction history.
/// Source evidence must resolve to a current owner message in the same profile/conversation.</summary>
public interface IJournalRepository
{
    Task SaveConversationAsync(Conversation conversation, CancellationToken ct = default);
    Task AppendMessageAsync(JournalMessage message, CancellationToken ct = default);
    Task SaveProposalAsync(ExtractionRevision proposal, CancellationToken ct = default);
    Task<IReadOnlyList<JournalMessage>> ReadMessagesAsync(Guid profileId, Guid conversationId, CancellationToken ct = default);
    Task<IReadOnlyList<ExtractionRevision>> ReadHistoryAsync(Guid profileId, Guid extractionId, CancellationToken ct = default);
    Task<IReadOnlyList<ExtractionRevision>> ReadMemoryAsync(Guid profileId, Guid conversationId, CancellationToken ct = default);
}
