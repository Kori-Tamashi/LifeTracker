namespace LifeTracker.Journal.Application;

public interface IJournalAudioTranscriber
{
    /// <summary>Transcribes durable local audio or returns null when no speech was detected.</summary>
    Task<string?> TranscribeAsync(string audioPath, CancellationToken ct);
}
