using System.Security.Cryptography;
using System.Text.Json;
using LifeTracker.Journal.Application;
using LifeTracker.Journal.Contracts;

namespace LifeTracker.Journal.Infrastructure;

public sealed class HmacJournalFeedCursorCodec : IJournalFeedCursorCodec
{
    private readonly byte[] key;
    private sealed record Payload(long W, long M, Guid I, long E, string H);
    public HmacJournalFeedCursorCodec(byte[] key)
    {
        if (key.Length < 32) { throw new ArgumentException("Cursor key too short.", nameof(key)); }
        this.key = (byte[])key.Clone();
    }
    public string Encode(JournalFeedCursor value)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(new Payload(value.Watermark, value.LastMilliseconds, value.LastId, value.Expires, value.QueryHash));
        return Convert.ToBase64String(body).TrimEnd('=').Replace('+', '-').Replace('/', '_') + "." + Convert.ToHexString(HMACSHA256.HashData(key, body));
    }
    public JournalFeedCursor Decode(string value)
    {
        try
        {
            if (value.Length > 512) { throw new InvalidJournalCursorException(); }
            var parts = value.Split('.');
            if (parts.Length != 2) { throw new InvalidJournalCursorException(); }
            var encoded = parts[0].Replace('-', '+').Replace('_', '/');
            var body = Convert.FromBase64String(encoded.PadRight((encoded.Length + 3) / 4 * 4, '='));
            if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(parts[1]), HMACSHA256.HashData(key, body)))
            {
                throw new InvalidJournalCursorException();
            }
            var payload = JsonSerializer.Deserialize<Payload>(body) ?? throw new InvalidJournalCursorException();
            if (payload.W < 0 || payload.M < 0 || payload.I == Guid.Empty || string.IsNullOrEmpty(payload.H)) { throw new InvalidJournalCursorException(); }
            return new(payload.W, payload.M, payload.I, payload.E, payload.H);
        }
        catch (Exception error) when (error is FormatException or JsonException or OverflowException)
        {
            throw new InvalidJournalCursorException();
        }
    }
}
