using LifeTracker.Application.Abstractions;
using LifeTracker.Journal.Application;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;
using LifeTracker.Testing;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed class BehaviorPatternHandlerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private sealed class Clock : IUtcClock { public DateTimeOffset UtcNow => JournalSamples.Now; }
    private sealed class Repository : IBehaviorPatternRepository
    {
        public BehaviorEvidenceWrite? Written { get; private set; }
        public BehaviorPatternSnapshot? Snapshot { get; set; }
        public Task<BehaviorEvidenceReceipt> PutAsync(BehaviorEvidenceWrite write, CancellationToken ct)
        {
            Written = write;
            return Task.FromResult(new BehaviorEvidenceReceipt(write.Command.CommandId, write.PatternId, 1, write.ExtractionId));
        }
        public Task<IReadOnlyList<BehaviorPatternSummary>> ListAsync(Guid profileId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<BehaviorPatternSummary>>([]);
        public Task<BehaviorPatternSnapshot?> ReadAsync(Guid profileId, Guid patternId, CancellationToken ct) => Task.FromResult(Snapshot);
    }

    private static PutBehaviorEvidenceCommand Command() => new(JournalSamples.Profile, Guid.NewGuid(), "synthetic-evidence-key",
        null, null, "Синтетическое наблюдение", JournalSamples.Message, 1, null, "Синтетическое событие",
        "Синтетическая цитата", BehaviorEvidenceValidation.MoscowDay(JournalSamples.Now), null, true, false);

    private static BehaviorPatternSnapshot Snapshot()
    {
        var message = new JournalMessage(JournalSamples.Profile, JournalSamples.Message, JournalSamples.ConversationId,
            Guid.NewGuid(), JournalSpeaker.Owner, "Синтетическое событие.", JournalSamples.Now);
        var episode = Guid.NewGuid();
        var claim = new ExtractionCandidate(Guid.NewGuid(), ExtractionKind.Event, "Событие", ClaimSubject.Owner,
            ClaimPolarity.Affirmed, new(message.ProfileId, message.ConversationId, message.Id, 1, message.Text, 0, message.Text.Length),
            ClaimModality.ReportedOccurrence, episodeId: episode);
        var extraction = ExtractionRevision.Propose(message.ProfileId, Guid.NewGuid(), message.ConversationId,
            message.SourceEventId, "synthetic-owner-confirmed", [claim], JournalSamples.Now, true);
        var binding = new BehaviorPatternBinding(extraction.Id, claim.Id, message.Id, 1, episode,
            BehaviorEvidenceValidation.MoscowDay(JournalSamples.Now), BehaviorEvidenceRelation.Supports);
        return new(new(message.ProfileId, Guid.NewGuid(), "Синтетическое наблюдение", 1, [binding]), [(binding, extraction, message)]);
    }

    [Fact]
    public async Task OwnerWriteGetsStableFingerprintAndExplicitClockAndIdentities()
    {
        var repository = new Repository();
        var command = Command();
        var receipt = await new PutBehaviorEvidenceHandler(repository, new Clock()).ExecuteAsync(command, Ct);
        Assert.NotEqual(Guid.Empty, receipt.PatternId);
        Assert.NotEqual(Guid.Empty, receipt.ExtractionId);
        var write = Assert.IsType<BehaviorEvidenceWrite>(repository.Written);
        Assert.Equal(JournalSamples.Now, write.At);
        Assert.Equal(BehaviorEvidenceValidation.Fingerprint(command with { CommandId = Guid.NewGuid() }), write.Fingerprint);
        Assert.NotEqual(write.Fingerprint, BehaviorEvidenceValidation.Fingerprint(command with { Occurred = false }));
        Assert.NotEqual(write.Fingerprint, BehaviorEvidenceValidation.Fingerprint(command with { Contradicts = true }));
        Assert.Equal(new DateOnly(2026, 12, 28), BehaviorEvidenceValidation.MoscowDay(DateTimeOffset.Parse("2026-12-27T21:01:00Z")));
        BehaviorEvidenceValidation.RequireOccurrenceDate(new DateOnly(2026, 12, 28), DateTimeOffset.Parse("2026-12-27T21:01:00Z"));
        Assert.Throws<ArgumentException>(() => BehaviorEvidenceValidation.RequireOccurrenceDate(new DateOnly(2026, 12, 29), DateTimeOffset.Parse("2026-12-27T21:01:00Z")));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PutBehaviorEvidenceHandler(repository, new Clock()).ExecuteAsync(command, cancellation.Token));
    }

    [Fact]
    public void InvalidOrIncompleteOwnerCommandsAreRejected()
    {
        var command = Command();
        PutBehaviorEvidenceCommand[] invalid = [command with { ProfileId = Guid.Empty }, command with { CommandId = Guid.Empty },
            command with { MessageId = Guid.Empty }, command with { ExpectedMessageRevision = 0 }, command with { EpisodeId = Guid.Empty },
            command with { PatternId = Guid.Empty }, command with { ExtractionId = Guid.Empty }, command with { Title = null },
            command with { ExpectedPatternRevision = 1 }, command with { ExtractionId = Guid.NewGuid() },
            command with { PatternId = Guid.NewGuid(), Title = null }, command with { PatternId = Guid.NewGuid(), ExpectedPatternRevision = 1 },
            command with { PatternId = Guid.NewGuid(), Title = null, ExpectedPatternRevision = 0 }, command with { IdempotencyKey = "short" },
            command with { IdempotencyKey = new string('x', 129) }, command with { IdempotencyKey = "synthetic\nkey" },
            command with { Description = new string('x', 501) }, command with { Quote = new string('x', 1001) }];
        foreach (var item in invalid) { Assert.Throws<ArgumentException>(() => BehaviorEvidenceValidation.Fingerprint(item)); }
        Assert.Throws<ArgumentNullException>(() => BehaviorEvidenceValidation.Fingerprint(null!));
    }

    [Fact]
    public async Task ReadReturnsTraceableCurrentEvidenceAndMoscowCalendarAssessment()
    {
        var snapshot = Snapshot();
        var repository = new Repository { Snapshot = snapshot };
        var query = new ReadBehaviorPatternsQuery(repository, new Clock());
        var result = await query.GetAsync(snapshot.Pattern.ProfileId, snapshot.Pattern.Id, Ct);
        Assert.Equal("insufficient_evidence", result.Assessment.Status);
        Assert.Equal(1, result.Assessment.IndependentEpisodes);
        Assert.Equal("supports", Assert.Single(result.Evidence).Relation);
        Assert.Equal(snapshot.Evidence[0].Extraction.Candidates[0].Evidence.Quote, Assert.Single(result.Evidence).Quote);
        Assert.Empty(await query.ListAsync(JournalSamples.Profile, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => query.ListAsync(Guid.Empty, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => query.GetAsync(Guid.Empty, snapshot.Pattern.Id, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => query.GetAsync(Guid.NewGuid(), snapshot.Pattern.Id, Ct));
        repository.Snapshot = null;
        await Assert.ThrowsAsync<BehaviorPatternNotFoundException>(() => query.GetAsync(JournalSamples.Profile, Guid.NewGuid(), Ct));
    }

    [Fact]
    public async Task InconsistentOrCrossProfileReadModelsAreRejected()
    {
        var snapshot = Snapshot();
        var repository = new Repository();
        var query = new ReadBehaviorPatternsQuery(repository, new Clock());
        repository.Snapshot = snapshot with { Evidence = [] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => query.GetAsync(snapshot.Pattern.ProfileId, snapshot.Pattern.Id, Ct));
        var item = snapshot.Evidence[0];
        var other = new JournalMessage(Guid.NewGuid(), item.Message.Id, item.Message.ConversationId,
            item.Message.SourceEventId, JournalSpeaker.Owner, item.Message.Text, JournalSamples.Now);
        repository.Snapshot = snapshot with { Evidence = [(item.Binding, item.Extraction, other)] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => query.GetAsync(snapshot.Pattern.ProfileId, snapshot.Pattern.Id, Ct));
    }
}
