using LifeTracker.Journal.Application;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;

namespace LifeTracker.Journal.Infrastructure;

public sealed partial class SqliteJournalRepository : IJournalMessageHistoryReader
{
    public Task<IReadOnlyList<JournalHistoryItem>> ReadHistoryPageAsync(Guid profileId, Guid messageId,
        int? beforeRevision, int take, CancellationToken ct) => store.WithConnectionAsync(async () =>
    {
        if (beforeRevision is < 1 || take is < 1 or > 101) { throw new ArgumentException("Invalid history boundary."); }
        var current = await RowsAsync(profileId, MessageKind, messageId, currentOnly: true, null, ct);
        if (current.Count != 1 || Message(profileId, current[0]).Speaker != JournalSpeaker.Owner)
        {
            throw new JournalMessageNotFoundException();
        }
        await using var command = Command("""
            SELECT revision,status,body_json,recorded_ms FROM revisions
            WHERE profile_id=$p AND entity_id=$id AND ($before IS NULL OR revision<$before)
            ORDER BY revision DESC LIMIT $take;
            """, null, ("$p", Id(profileId)), ("$id", Id(messageId)),
            ("$before", beforeRevision is null ? DBNull.Value : beforeRevision.Value), ("$take", take));
        var result = new List<JournalHistoryItem>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var message = Message(profileId, new(messageId, reader.GetInt32(0), reader.GetString(1), reader.GetString(2)));
            result.Add(new(message, DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(3))));
        }
        return (IReadOnlyList<JournalHistoryItem>)result.AsReadOnly();
    }, ct);
}
