using System.Buffers.Binary;
using System.Security.Cryptography;

namespace LifeTracker.Journal.Infrastructure;

/// <summary>Stages bounded, canonical PCM audio before a journal job can reference it.</summary>
public sealed class JournalAudioFiles(string profileRoot)
{
    private const int MaxBytes = 16 * 1024 * 1024;
    private readonly string directory = Path.Combine(Path.GetFullPath(profileRoot), "journal-audio");

    public async Task<string> StageAsync(ReadOnlyMemory<byte> audio, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // Own the bytes before an asynchronous write or integrity check.
        if (audio.Length > MaxBytes) { throw new ArgumentException("Journal audio is too large.", nameof(audio)); }
        var bytes = audio.ToArray();
        ValidateWave(bytes);
        var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var destination = Resolve(digest);
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, bufferSize: 65536, FileOptions.Asynchronous))
            {
                await stream.WriteAsync(bytes, ct);
                stream.Flush(flushToDisk: true);
            }
            ct.ThrowIfCancellationRequested();
            try { File.Move(temporary, destination); }
            catch (IOException) when (File.Exists(destination))
            {
                await using var existing = File.OpenRead(destination);
                if (existing.Length != bytes.Length ||
                    !CryptographicOperations.FixedTimeEquals(await SHA256.HashDataAsync(existing, ct), SHA256.HashData(bytes)))
                {
                    throw new InvalidDataException("Staged journal audio failed its integrity check.");
                }
            }
            return digest;
        }
        finally { File.Delete(temporary); }
    }

    public void RemoveUnreferenced(IReadOnlySet<string> activeDigests, CancellationToken ct)
    {
        if (!Directory.Exists(directory)) { return; }
        foreach (var path in Directory.EnumerateFiles(directory))
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileNameWithoutExtension(path);
            var suffix = Path.GetExtension(path);
            if ((suffix == ".wav" && IsDigest(name) && !activeDigests.Contains(name))
                || (suffix == ".tmp" && Guid.TryParseExact(name, "N", out _)))
            {
                File.Delete(path);
            }
        }
        if (!Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Directory.Delete(directory);
        }
    }

    private static bool IsDigest(string value) =>
        value.Length == 64 && value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    public string Resolve(string digest)
    {
        ArgumentNullException.ThrowIfNull(digest);
        if (!IsDigest(digest))
        {
            throw new ArgumentException("Invalid journal audio identifier.", nameof(digest));
        }
        return Path.Combine(directory, digest + ".wav");
    }

    private static void ValidateWave(ReadOnlySpan<byte> audio)
    {
        if (audio.Length < 44 || !audio[..4].SequenceEqual("RIFF"u8) || !audio[8..12].SequenceEqual("WAVE"u8)
            || BinaryPrimitives.ReadUInt32LittleEndian(audio[4..8]) != audio.Length - 8)
        {
            throw new ArgumentException("Expected RIFF/WAVE audio.", nameof(audio));
        }
        var format = false;
        var samples = false;
        var remaining = audio[12..];
        while (remaining.Length >= 8)
        {
            var size = BinaryPrimitives.ReadUInt32LittleEndian(remaining[4..8]);
            if (size > remaining.Length - 8 || size + (size & 1) > remaining.Length - 8)
            {
                throw new ArgumentException("Truncated WAVE chunk.", nameof(audio));
            }
            var data = remaining.Slice(8, (int)size);
            if (remaining[..4].SequenceEqual("fmt "u8))
            {
                if (format || data.Length < 16 || BinaryPrimitives.ReadUInt16LittleEndian(data) != 1
                    || BinaryPrimitives.ReadUInt16LittleEndian(data[2..]) != 1
                    || BinaryPrimitives.ReadUInt32LittleEndian(data[4..]) != 16000
                    || BinaryPrimitives.ReadUInt32LittleEndian(data[8..]) != 32000
                    || BinaryPrimitives.ReadUInt16LittleEndian(data[12..]) != 2
                    || BinaryPrimitives.ReadUInt16LittleEndian(data[14..]) != 16)
                {
                    throw new ArgumentException("Expected mono 16 kHz, 16-bit PCM.", nameof(audio));
                }
                format = true;
            }
            if (remaining[..4].SequenceEqual("data"u8))
            {
                if (!format || samples || data.IsEmpty || (size & 1) != 0)
                {
                    throw new ArgumentException("Invalid WAVE sample data.", nameof(audio));
                }
                samples = true;
            }
            remaining = remaining[(8 + (int)(size + (size & 1)))..];
        }
        if (!remaining.IsEmpty || !format || !samples)
        {
            throw new ArgumentException("Incomplete WAVE audio.", nameof(audio));
        }
    }
}
