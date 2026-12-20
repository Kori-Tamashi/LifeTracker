using System.Text.Json;
using LifeTracker.Journal.Infrastructure;
using LifeTracker.Operations.Application;
using LifeTracker.Operations.Domain;

namespace LifeTracker.Host;

/// <summary>Stages audio before acknowledging a durable transcription job.</summary>
internal sealed class JournalAudioIntake(JournalAudioFiles files, IJobQueue queue)
{
    internal const string TranscriptionKind = "journal.transcribe";

    public async Task<JobReceipt> AcceptAsync(
        Guid profileId, Guid commandId, string idempotencyKey, ReadOnlyMemory<byte> audio, CancellationToken ct)
    {
        if (profileId == Guid.Empty || commandId == Guid.Empty)
        {
            throw new ArgumentException("Expected a profile and command identity.");
        }
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length is < 8 or > 128
            || idempotencyKey.Any(char.IsControl))
        {
            throw new ArgumentException("Invalid audio intake idempotency key.", nameof(idempotencyKey));
        }
        var digest = await files.StageAsync(audio, ct);
        return await queue.EnqueueAsync(new JobSubmission(profileId, commandId, Guid.NewGuid(),
            "journal.audio", idempotencyKey, TranscriptionKind, JsonSerializer.Serialize(new { digest })), ct);
    }
}
