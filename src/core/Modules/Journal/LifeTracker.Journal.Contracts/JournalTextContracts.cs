namespace LifeTracker.Journal.Contracts;

public sealed record AcceptJournalTextCommand(Guid ProfileId, Guid CommandId, string IdempotencyKey,
    Guid? ConversationId, string Text);
public sealed record JournalTextReceipt(Guid CommandId, Guid MessageId, Guid ConversationId, int Revision, DateTimeOffset RecordedAt);
public sealed record JournalTextRecord(Guid Id, Guid ConversationId, int Revision, string Role, string Text, DateTimeOffset RecordedAt);

public interface IAcceptJournalText
{
    Task<JournalTextReceipt> ExecuteAsync(AcceptJournalTextCommand command, CancellationToken ct = default);
}
public interface IGetJournalMessage
{
    Task<JournalTextRecord> ExecuteAsync(Guid profileId, Guid messageId, CancellationToken ct = default);
}
public sealed class JournalMessageNotFoundException : Exception;
public sealed class JournalTextIdempotencyConflictException : Exception;
public sealed class JournalMessageRevisionConflictException : Exception;
public sealed record CorrectJournalTextCommand(Guid ProfileId, Guid CommandId, string IdempotencyKey,
    Guid MessageId, int ExpectedRevision, string Text);
public sealed record JournalTextCorrectionReceipt(Guid CommandId, Guid MessageId, int Revision);
public interface ICorrectJournalText
{
    Task<JournalTextCorrectionReceipt> ExecuteAsync(CorrectJournalTextCommand command, CancellationToken ct = default);
}

public sealed record JournalTextPage(IReadOnlyList<JournalTextRecord> Items, string? NextCursor);
public interface IListJournalMessages
{
    Task<JournalTextPage> ExecuteAsync(Guid profileId, int limit = 50, string? cursor = null, CancellationToken ct = default);
}
public sealed class InvalidJournalCursorException : Exception;
