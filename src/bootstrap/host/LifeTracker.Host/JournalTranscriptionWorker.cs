using System.Text.Json;
using LifeTracker.Journal.Application;
using LifeTracker.Journal.Infrastructure;
using LifeTracker.Operations.Domain;
using LifeTracker.Operations.Infrastructure;

namespace LifeTracker.Host;

internal sealed class JournalTranscriptionWorker(
    JournalAudioFiles files, SqliteJobQueue queue, IJournalAudioTranscriber transcriber)
{
    private readonly string owner = "journal-transcriber:" + Guid.NewGuid().ToString("N");

    internal async Task<bool> RunOnceAsync(Guid profileId, CancellationToken ct)
    {
        var job = await queue.ClaimByKindAsync(profileId, owner, TimeSpan.FromSeconds(60),
            JournalAudioIntake.TranscriptionKind, ct);
        if (job is null) { return false; }

        try
        {
            return await TranscribeClaimAsync(job, ct);
        }
        finally
        {
            if (ct.IsCancellationRequested)
            {
                using var releaseBudget = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { await queue.ReleaseAsync(job.Token, releaseBudget.Token); }
                catch (OperationCanceledException) when (releaseBudget.IsCancellationRequested)
                {
                    // The persisted lease still makes the job recoverable after expiry.
                }
            }
        }
    }

    private async Task<bool> TranscribeClaimAsync(ClaimedJob job, CancellationToken ct)
    {
        string? transcript;
        try
        {
            using var document = JsonDocument.Parse(job.InputJson);
            if (!document.RootElement.TryGetProperty("digest", out var digestNode) || digestNode.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException("Transcription job is missing its audio identifier.");
            }
            transcript = await transcriber.TranscribeAsync(files.Resolve(digestNode.GetString()!), ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await queue.FailAsync(job.Token, JobFailureKind.Timeout, ct);
            return true;
        }
        catch (Exception error) when (error is ArgumentException or JsonException or InvalidDataException)
        {
            await queue.FailAsync(job.Token, JobFailureKind.Validation, ct);
            return true;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            await queue.FailAsync(job.Token, JobFailureKind.Unavailable, ct);
            return true;
        }

        await queue.CompleteAsync(job.Token, JsonSerializer.Serialize(new
        {
            status = transcript is null ? "no_speech" : "transcribed",
            transcript,
        }), ct);
        return true;
    }
}
