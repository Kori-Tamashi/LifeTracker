namespace LifeTracker.Journal.Contracts;

public sealed record JournalAudioReceipt(Guid CommandId, Guid JobId);
public sealed record JournalAudioStatus(Guid JobId, string State, string? Outcome, string? Transcript);

public interface IJournalAudioJobs
{
    Task<JournalAudioReceipt> AcceptAsync(Guid profileId, Guid commandId, string key, ReadOnlyMemory<byte> audio, CancellationToken ct);
    Task<JournalAudioStatus?> ReadAsync(Guid profileId, Guid jobId, CancellationToken ct);
}

public sealed class JournalAudioConflictException : Exception;
