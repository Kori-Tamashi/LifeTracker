using LifeTracker.Journal.Application;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;
using Microsoft.Data.Sqlite;

namespace LifeTracker.Journal.Infrastructure;

public sealed partial class SqliteJournalRepository
{
    private const string TextAcceptance = "journal.text";

    public Task<JournalTextReceipt?> FindTextReceiptAsync(Guid profileId, string key, string fingerprint, CancellationToken ct) =>
        store.WithConnectionAsync(() => TextReceiptAsync(profileId, key, fingerprint, null, ct), ct);

    private async Task<JournalTextReceipt?> TextReceiptAsync(Guid profileId, string key, string fingerprint, SqliteTransaction? tx, CancellationToken ct)
    {
        await using var command = Command("SELECT payload_hash,receipt_json FROM source_events WHERE profile_id=$p AND source=$source AND external_id=$key;", tx,
            ("$p", Id(profileId)), ("$source", TextAcceptance), ("$key", key));
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) { return null; }
        if (reader.GetString(0) != fingerprint) { throw new JournalTextIdempotencyConflictException(); }
        return Decode<JournalTextReceipt>(reader.GetString(1));
    }

    public async Task<JournalTextReceipt> AcceptTextAsync(JournalTextCommit commit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(commit);
        var command = commit.Command;
        var fingerprint = JournalTextValidation.Fingerprint(command);
        ArgumentNullException.ThrowIfNull(commit.Message);
        var message = commit.Message;
        if (fingerprint != commit.Fingerprint || message.ProfileId != command.ProfileId || message.Text != command.Text
            || message.Speaker != JournalSpeaker.Owner || message.Revision != 1
            || (command.ConversationId is null) != (commit.NewConversation is not null)
            || (command.ConversationId is { } conversationId && conversationId != message.ConversationId)
            || (commit.NewConversation is { } conversation && (conversation.ProfileId != command.ProfileId
                || conversation.Id != message.ConversationId || conversation.Title != "Запись дневника" || conversation.OpenedAt != message.RecordedAt)))
        {
            throw new ArgumentException("Acceptance commit does not match the owner text command.", nameof(commit));
        }
        try
        {
            return await store.WithConnectionAsync(async () =>
            {
                ct.ThrowIfCancellationRequested();
                await using var tx = store.Connection.BeginTransaction(deferred: false);
                var replay = await TextReceiptAsync(command.ProfileId, command.IdempotencyKey, fingerprint, tx, ct);
                if (replay is not null) { return replay; }
                if (commit.NewConversation is { } created)
                {
                    if (!await InsertInitialAsync(command.ProfileId, created.Id, ConversationKind, created.OpenedAt, "owner", "accepted",
                        Encode(new ConversationBody(1, created.Title, created.OpenedAt)), tx, ct))
                    {
                        throw new JournalTextIdempotencyConflictException();
                    }
                }
                else
                {
                    var conversations = await RowsAsync(command.ProfileId, ConversationKind, message.ConversationId, currentOnly: true, tx, ct);
                    if (conversations.Count != 1) { throw new JournalMessageNotFoundException(); }
                    await RequireConversationAsync(command.ProfileId, message.ConversationId, tx, ct);
                }
                var body = Encode(new MessageBody(1, message.ConversationId, message.SourceEventId, message.Speaker, message.Text, message.RecordedAt));
                if (!await InsertInitialAsync(command.ProfileId, message.Id, MessageKind, message.RecordedAt, "owner", "accepted", body, tx, ct))
                {
                    throw new JournalTextIdempotencyConflictException();
                }
                await ReceiptAsync(command.ProfileId, message.SourceEventId, MessageKind, Id(message.Id), Hash(body),
                    Encode(new WriteReceipt(message.Id, message.ConversationId)), message.RecordedAt, tx, ct);
                var receipt = new JournalTextReceipt(command.CommandId, message.Id, message.ConversationId, 1, message.RecordedAt);
                await ReceiptAsync(command.ProfileId, command.CommandId, TextAcceptance, command.IdempotencyKey, fingerprint,
                    Encode(receipt), message.RecordedAt, tx, ct);
                ct.ThrowIfCancellationRequested();
                await tx.CommitAsync(ct);
                return receipt;
            }, ct);
        }
        catch (SqliteException e) when (e.SqliteExtendedErrorCode is 1555 or 2067)
        {
            throw new JournalTextIdempotencyConflictException();
        }
    }

    public Task<JournalMessage?> FindMessageAsync(Guid profileId, Guid messageId, CancellationToken ct) => store.WithConnectionAsync(async () =>
    {
        var rows = await RowsAsync(profileId, MessageKind, messageId, currentOnly: true, null, ct);
        return rows.Count == 0 ? null : Message(profileId, rows.Single());
    }, ct);
}
