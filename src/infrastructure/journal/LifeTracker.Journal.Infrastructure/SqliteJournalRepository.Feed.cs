using LifeTracker.Journal.Application;
using LifeTracker.Journal.Contracts;

namespace LifeTracker.Journal.Infrastructure;

public sealed partial class SqliteJournalRepository
{
    /// <summary>Materializes legacy message revisions in the shared durable sequence, without changing schema or snapshots.</summary>
    public Task PrepareMessageFeedAsync(Guid profileId, CancellationToken ct = default) => WriteAsync(async tx =>
    {
        await using var command = Command("""
            INSERT INTO state_commits(profile_id,entity_id,revision)
            SELECT r.profile_id,r.entity_id,r.revision FROM revisions r
            JOIN entities e ON e.profile_id=r.profile_id AND e.id=r.entity_id AND e.kind=$kind
            WHERE r.profile_id=$p AND NOT EXISTS(SELECT 1 FROM state_commits c
                WHERE c.profile_id=r.profile_id AND c.entity_id=r.entity_id AND c.revision=r.revision)
            ORDER BY r.entity_id,r.revision;
            """, tx, ("$p", Id(profileId)), ("$kind", MessageKind));
        await command.ExecuteNonQueryAsync(ct);
    }, ct);

    public Task<JournalFeedSlice> ReadFeedAsync(Guid profileId, long? watermark, long? lastMilliseconds, Guid? lastId, int take, CancellationToken ct) =>
        store.WithConnectionAsync(async () =>
        {
            if (watermark is < 0 || take is < 1 or > 101 || (lastMilliseconds is null) != (lastId is null))
            {
                throw new ArgumentException("Invalid feed boundary.");
            }
            if (watermark is null)
            {
                await using var sequence = Command("SELECT COALESCE(MAX(sequence),0) FROM state_commits WHERE profile_id=$p;", null, ("$p", Id(profileId)));
                watermark = Convert.ToInt64(await sequence.ExecuteScalarAsync(ct));
            }
            await using var command = Command("""
                WITH memory AS (SELECT COUNT(*) AS epoch FROM revisions mr JOIN entities me
                    ON me.profile_id=mr.profile_id AND me.id=mr.entity_id
                    WHERE me.profile_id=$p AND me.kind=$extraction)
                SELECT e.id,r.revision,r.status,r.body_json,original.recorded_ms,answer.entity_id,answer.status,answer.body_json FROM entities e CROSS JOIN memory
                JOIN revisions r ON r.profile_id=e.profile_id AND r.entity_id=e.id
                JOIN revisions original ON original.profile_id=e.profile_id AND original.entity_id=e.id AND original.revision=1
                LEFT JOIN source_events reply ON reply.profile_id=e.profile_id AND reply.source=$reply
                    AND (reply.external_id=e.id || ':' || r.revision || ':' || memory.epoch
                        OR (memory.epoch=0 AND reply.external_id=e.id || ':' || r.revision
                            AND NOT EXISTS(SELECT 1 FROM source_events modern WHERE modern.profile_id=e.profile_id
                                AND modern.source=$reply AND modern.external_id=e.id || ':' || r.revision || ':0')))
                LEFT JOIN revisions answer ON answer.profile_id=e.profile_id AND answer.revision=1
                    AND answer.entity_id=json_extract(reply.receipt_json,'$.EntityId')
                    AND EXISTS(SELECT 1 FROM state_commits c WHERE c.profile_id=answer.profile_id
                        AND c.entity_id=answer.entity_id AND c.revision=answer.revision AND c.sequence<=$watermark)
                WHERE e.profile_id=$p AND e.kind=$kind
                    AND r.revision=(SELECT MAX(c.revision) FROM state_commits c
                        WHERE c.profile_id=e.profile_id AND c.entity_id=e.id AND c.sequence<=$watermark)
                    AND json_extract(r.body_json,'$.Speaker')=0
                    AND ($last IS NULL OR original.recorded_ms<$last OR (original.recorded_ms=$last AND e.id>$id))
                ORDER BY original.recorded_ms DESC,e.id ASC LIMIT $take;
                """, null, ("$p", Id(profileId)), ("$kind", MessageKind), ("$watermark", watermark.Value), ("$reply", ReplySource), ("$extraction", ExtractionKindName),
                ("$last", lastMilliseconds is null ? DBNull.Value : lastMilliseconds.Value), ("$id", lastId is null ? DBNull.Value : Id(lastId.Value)), ("$take", take));
            var items = new List<JournalFeedItem>();
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var raw = new Raw(Guid.Parse(reader.GetString(0)), reader.GetInt32(1), reader.GetString(2), reader.GetString(3));
                JournalSavedReply? savedReply = null;
                if (!reader.IsDBNull(5))
                {
                    var answer = Message(profileId, new Raw(Guid.Parse(reader.GetString(5)), 1, reader.GetString(6), reader.GetString(7)));
                    savedReply = new(answer.Id, answer.Text, answer.RecordedAt);
                }
                items.Add(new(Message(profileId, raw), reader.GetInt64(4), savedReply));
            }
            return new JournalFeedSlice(watermark.Value, items.AsReadOnly());
        }, ct);
}
