using System.Text.Json;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Infrastructure;
using LifeTracker.Operations.Application;
using LifeTracker.Operations.Infrastructure;

namespace LifeTracker.Host;

internal sealed class JournalAudioService(
    Guid profile, JournalAudioIntake intake, JournalTranscriptionWorker worker, SqliteJobQueue queue,
    JournalAudioFiles files, ILogger<JournalAudioService> logger)
    : BackgroundService, IJournalAudioJobs
{
    // A file may be staged before its reference exists in SQLite.
    private readonly SemaphoreSlim intakeGate = new(1);

    public async Task<JournalAudioReceipt> AcceptAsync(
        Guid profileId, Guid commandId, string key, ReadOnlyMemory<byte> audio, CancellationToken ct)
    {
        if (profileId != profile) { throw new ArgumentException("Invalid audio profile.", nameof(profileId)); }
        await intakeGate.WaitAsync(ct);
        try
        {
            var receipt = await intake.AcceptAsync(profileId, commandId, key, audio, ct);
            return new(receipt.CommandId, receipt.JobId);
        }
        catch (JobConflictException) { throw new JournalAudioConflictException(); }
        finally { intakeGate.Release(); }
    }

    public async Task<JournalAudioStatus?> ReadAsync(Guid profileId, Guid jobId, CancellationToken ct)
    {
        if (profileId != profile) { return null; }
        var snapshot = await queue.GetAsync(profileId, jobId, ct);
        if (snapshot is null) { return null; }
        var state = JsonNamingPolicy.SnakeCaseLower.ConvertName(snapshot.State.ToString());
        if (snapshot.ResultJson is not { } result) { return new(jobId, state, null, null); }
        using var json = JsonDocument.Parse(result);
        return new(jobId, state, json.RootElement.GetProperty("status").GetString(),
            json.RootElement.GetProperty("transcript").GetString());
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        long nextCleanup = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            if (Environment.TickCount64 >= nextCleanup)
            {
                await CleanAudioAsync(stoppingToken);
                nextCleanup = Environment.TickCount64 + 10_000;
            }
            if (!await worker.RunOnceAsync(profile, stoppingToken))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), stoppingToken);
            }
        }
    }

    private async Task CleanAudioAsync(CancellationToken ct)
    {
        await intakeGate.WaitAsync(ct);
        try
        {
            var inputs = await queue.ListActiveInputsAsync(profile, JournalAudioIntake.TranscriptionKind, ct);
            var active = inputs.Select(input => input.GetProperty("digest").GetString()
                ?? throw new InvalidDataException("Missing journal audio reference.")).ToHashSet(StringComparer.Ordinal);
            files.RemoveUnreferenced(active, ct);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            logger.LogWarning("Journal audio cleanup will retry ({FailureType}).", error.GetType().Name);
        }
        finally { intakeGate.Release(); }
    }

}
