using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;

namespace LifeTracker.Journal.Application;

public sealed record JournalHistoryItem(JournalMessage Message, DateTimeOffset SavedAt);
public interface IJournalMessageHistoryReader
{
    Task<IReadOnlyList<JournalHistoryItem>> ReadHistoryPageAsync(Guid profileId, Guid messageId,
        int? beforeRevision, int take, CancellationToken ct);
}

public sealed class JournalTextHistoryQuery(IJournalMessageHistoryReader reader) : IGetJournalTextHistory
{
    public async Task<JournalTextHistoryPage> ExecuteAsync(Guid profileId, Guid messageId, int limit = 25,
        int? beforeRevision = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (profileId == Guid.Empty || messageId == Guid.Empty || limit is < 1 or > 100 || beforeRevision is < 1)
        {
            throw new ArgumentException("Invalid history scope or boundary.");
        }
        var rows = await reader.ReadHistoryPageAsync(profileId, messageId, beforeRevision, limit + 1, ct);
        if (rows.Count > limit + 1 || rows.Any(r => r.Message.ProfileId != profileId || r.Message.Id != messageId
            || r.Message.Speaker != JournalSpeaker.Owner || (beforeRevision is not null && r.Message.Revision >= beforeRevision)))
        {
            throw new InvalidOperationException("History reader returned data outside the requested scope.");
        }
        for (var i = 1; i < rows.Count; i++)
        {
            if (rows[i].Message.Revision >= rows[i - 1].Message.Revision) { throw new InvalidOperationException("History revisions must strictly descend."); }
        }
        var items = rows.Take(limit).Select(r => new JournalTextVersion(r.Message.Revision, r.Message.Text, r.SavedAt.ToUniversalTime())).ToArray();
        return new(messageId, Array.AsReadOnly(items), rows.Count > limit ? items[^1].Revision : null);
    }
}
