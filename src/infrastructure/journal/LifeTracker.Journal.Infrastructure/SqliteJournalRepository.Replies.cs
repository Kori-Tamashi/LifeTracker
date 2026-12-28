using LifeTracker.Journal.Application;
using LifeTracker.Journal.Domain;
using Microsoft.Data.Sqlite;

namespace LifeTracker.Journal.Infrastructure;

public sealed partial class SqliteJournalRepository
{
    private const string ReplySource = "journal.reply";

    public Task<long> ReadMemoryEpochAsync(Guid profileId, CancellationToken ct = default) =>
        store.WithConnectionAsync(() => MemoryEpochAsync(profileId, null, ct), ct);

    // Append-only extraction history advances even when a source is invalidated or a claim is rejected.
    // Counting revisions also covers legacy extractions created before the shared commit sequence existed.
    private async Task<long> MemoryEpochAsync(Guid profileId, SqliteTransaction? tx, CancellationToken ct)
    {
        await using var query = Command("""
            SELECT COUNT(*) FROM revisions r JOIN entities e
                ON e.profile_id=r.profile_id AND e.id=r.entity_id
            WHERE e.profile_id=$profile AND e.kind=$kind;
            """, tx, ("$profile", Id(profileId)), ("$kind", ExtractionKindName));
        return Convert.ToInt64(await query.ExecuteScalarAsync(ct));
    }

    public Task<JournalMessage?> FindCurrentReplyAsync(
        Guid profileId, Guid ownerMessageId, int ownerRevision, CancellationToken ct = default) =>
        store.WithConnectionAsync<JournalMessage?>(async () =>
        {
            await using var tx = store.Connection.BeginTransaction(deferred: true);
            var rows = await RowsAsync(profileId, MessageKind, ownerMessageId, currentOnly: true, tx, ct);
            if (rows.SingleOrDefault() is not { } row || row.Revision != ownerRevision
                || Message(profileId, row).Speaker != JournalSpeaker.Owner)
            {
                return null;
            }

            var epoch = await MemoryEpochAsync(profileId, tx, ct);
            var receipt = await FindReplyReceiptAsync(profileId, ReplyTurnKey(ownerMessageId, ownerRevision, epoch), tx, ct);
            if (receipt is null && epoch == 0)
            {
                receipt = await FindReplyReceiptAsync(profileId, FormattableString.Invariant($"{Id(ownerMessageId)}:{ownerRevision}"), tx, ct);
            }
            return receipt is null ? null : await ReadMessageAsync(profileId, receipt.EntityId, 1, tx, ct);
        }, ct);

    public Task<JournalMessage?> AppendReplyAsync(
        JournalMessage reply, Guid ownerMessageId, int ownerRevision, IReadOnlyList<JournalSearchHit> memory, long expectedMemoryEpoch, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reply);
        if (reply.Speaker != JournalSpeaker.Assistant || reply.Revision != 1)
        {
            throw new ArgumentException("Expected an initial assistant reply.", nameof(reply));
        }
        if (ownerRevision < 1) { throw new ArgumentOutOfRangeException(nameof(ownerRevision)); }
        if (expectedMemoryEpoch < 0) { throw new ArgumentOutOfRangeException(nameof(expectedMemoryEpoch)); }
        var turnKey = ReplyTurnKey(ownerMessageId, ownerRevision, expectedMemoryEpoch);

        return store.WithConnectionAsync<JournalMessage?>(async () =>
        {
            await using var tx = store.Connection.BeginTransaction(deferred: false);
            if (await MemoryEpochAsync(reply.ProfileId, tx, ct) != expectedMemoryEpoch) { return null; }
            var rows = await RowsAsync(reply.ProfileId, MessageKind, ownerMessageId, currentOnly: true, tx, ct);
            if (rows.SingleOrDefault() is not { } row || row.Revision != ownerRevision) { return null; }
            var owner = Message(reply.ProfileId, row);
            if (owner.ConversationId != reply.ConversationId || owner.Speaker != JournalSpeaker.Owner) { return null; }

            if (await FindReplyReceiptAsync(reply.ProfileId, turnKey, tx, ct) is { } receipt)
            {
                return await ReadMessageAsync(reply.ProfileId, receipt.EntityId, 1, tx, ct);
            }

            foreach (var entry in memory.DistinctBy(hit => (hit.ExtractionId, hit.Revision)))
            {
                var current = await RowsAsync(reply.ProfileId, ExtractionKindName, entry.ExtractionId, currentOnly: true, tx, ct);
                if (current.SingleOrDefault() is not { Status: "accepted" } extraction || extraction.Revision != entry.Revision)
                {
                    return null;
                }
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

    private static string ReplyTurnKey(Guid ownerMessageId, int ownerRevision, long epoch) =>
        FormattableString.Invariant($"{Id(ownerMessageId)}:{ownerRevision}:{epoch}");

    private async Task<WriteReceipt?> FindReplyReceiptAsync(
        Guid profileId, string turnKey, SqliteTransaction tx, CancellationToken ct)
    {
        await using var query = Command("""
            SELECT receipt_json FROM source_events
            WHERE profile_id=$profile AND source=$source AND external_id=$turn;
            """, tx, ("$profile", Id(profileId)), ("$source", ReplySource), ("$turn", turnKey));
        return await query.ExecuteScalarAsync(ct) is string receipt ? Decode<WriteReceipt>(receipt) : null;
    }
}
