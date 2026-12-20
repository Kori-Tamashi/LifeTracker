using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LifeTracker.Application.Abstractions;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;

namespace LifeTracker.Journal.Application;

public sealed record JournalFeedItem(JournalMessage Message, long RecordedMilliseconds, JournalSavedReply? SavedReply = null);
public sealed record JournalFeedSlice(long Watermark, IReadOnlyList<JournalFeedItem> Items);
public sealed record JournalFeedCursor(long Watermark, long LastMilliseconds, Guid LastId, long Expires, string QueryHash);
public interface IJournalFeedReader
{
    Task<JournalFeedSlice> ReadFeedAsync(Guid profileId, long? watermark, long? lastMilliseconds, Guid? lastId, int take, CancellationToken ct);
}
public interface IJournalFeedCursorCodec
{
    string Encode(JournalFeedCursor value);
    JournalFeedCursor Decode(string value);
}

public sealed class JournalMessageFeedQuery(IJournalFeedReader reader, IJournalFeedCursorCodec codec, IUtcClock clock) : IListJournalMessages
{
    public async Task<JournalTextPage> ExecuteAsync(Guid profileId, int limit = 50, string? cursor = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (profileId == Guid.Empty || limit is < 1 or > 100) { throw new ArgumentException("Invalid feed scope or limit."); }
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("journal-feed-v1|" + profileId.ToString("D") + "|" + limit.ToString(CultureInfo.InvariantCulture))));
        var continuation = cursor is null ? null : codec.Decode(cursor);
        if (continuation is not null && (continuation.QueryHash != hash || continuation.Expires <= clock.UtcNow.ToUnixTimeSeconds()))
        {
            throw new InvalidJournalCursorException();
        }
        var slice = await reader.ReadFeedAsync(profileId, continuation?.Watermark, continuation?.LastMilliseconds, continuation?.LastId, limit + 1, ct);
        var page = slice.Items.Take(limit).ToArray();
        string? next = null;
        if (slice.Items.Count > limit)
        {
            var last = slice.Items[limit - 1];
            next = codec.Encode(new(slice.Watermark, last.RecordedMilliseconds, last.Message.Id,
                continuation?.Expires ?? clock.UtcNow.AddHours(24).ToUnixTimeSeconds(), hash));
        }
        return new(Array.AsReadOnly(page.Select(item => new JournalTextRecord(item.Message.Id, item.Message.ConversationId, item.Message.Revision,
            "owner", item.Message.Text, item.Message.RecordedAt, item.SavedReply)).ToArray()), next);
    }
}
