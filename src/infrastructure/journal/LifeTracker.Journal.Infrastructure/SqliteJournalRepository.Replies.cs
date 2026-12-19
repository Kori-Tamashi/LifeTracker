using LifeTracker.Journal.Domain;

namespace LifeTracker.Journal.Infrastructure;

public sealed partial class SqliteJournalRepository
{
    private const string ReplySource = "journal.reply";

    public Task<JournalMessage?> AppendReplyAsync(
        JournalMessage reply, Guid ownerMessageId, int ownerRevision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reply);
        if (reply.Speaker != JournalSpeaker.Assistant || reply.Revision != 1)
        {
            throw new ArgumentException("Expected an initial assistant reply.", nameof(reply));
        }
        if (ownerRevision < 1) { throw new ArgumentOutOfRangeException(nameof(ownerRevision)); }
        var turnKey = FormattableString.Invariant($"{Id(ownerMessageId)}:{ownerRevision}");

        return store.WithConnectionAsync<JournalMessage?>(async () =>
        {
            await using var tx = store.Connection.BeginTransaction(deferred: false);
            var rows = await RowsAsync(reply.ProfileId, MessageKind, ownerMessageId, currentOnly: true, tx, ct);
            if (rows.SingleOrDefault() is not { } row || row.Revision != ownerRevision) { return null; }
            var owner = Message(reply.ProfileId, row);
            if (owner.ConversationId != reply.ConversationId || owner.Speaker != JournalSpeaker.Owner) { return null; }

            await using var receiptQuery = Command("""
                SELECT receipt_json FROM source_events
                WHERE profile_id=$profile AND source=$source AND external_id=$turn;
                """, tx, ("$profile", Id(reply.ProfileId)), ("$source", ReplySource), ("$turn", turnKey));
            if (await receiptQuery.ExecuteScalarAsync(ct) is string prior)
            {
                var receipt = Decode<WriteReceipt>(prior);
                return await ReadMessageAsync(reply.ProfileId, receipt.EntityId, 1, tx, ct);
            }

            var body = Encode(new MessageBody(1, reply.ConversationId, reply.SourceEventId, reply.Speaker, reply.Text, reply.RecordedAt));
            if (!await InsertInitialAsync(reply.ProfileId, reply.Id, MessageKind, reply.RecordedAt, "assistant", "accepted", body, tx, ct))
            {
                throw new InvalidOperationException("Reply identifier is already in use.");
            }
            await ReceiptAsync(reply.ProfileId, reply.SourceEventId, ReplySource, turnKey, Hash(body),
                Encode(new WriteReceipt(reply.Id, reply.ConversationId)), reply.RecordedAt, tx, ct);
            await tx.CommitAsync(ct);
            return reply;
        }, ct);
    }
}
