using LifeTracker.Journal.Application;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests
{
    private PutBehaviorEvidenceCommand BehaviorCommandFor(Guid? pattern = null, int? expected = null, Guid? message = null,
        string quote = OwnerText, DateOnly? day = null, Guid? episode = null, bool contradicts = false,
        Guid? extraction = null, int messageRevision = 1) => new(profile, Guid.NewGuid(), "synthetic-behavior-" + Guid.NewGuid().ToString("N"),
            pattern, expected, pattern is null ? "Синтетические прогулки" : null, message ?? messageId, messageRevision,
            extraction, "Прогулка", quote, day ?? BehaviorEvidenceValidation.MoscowDay(Now), episode, true, contradicts);
    private Task<BehaviorEvidenceReceipt> PutBehavior(PutBehaviorEvidenceCommand command) =>
        new PutBehaviorEvidenceHandler(repository, new Clock()).ExecuteAsync(command, Ct);
    private Task<BehaviorPatternRecord> GetBehavior(Guid pattern) => new ReadBehaviorPatternsQuery(repository, new Clock()).GetAsync(profile, pattern, Ct);

    private async Task<Guid> BehaviorMessage(string text)
    {
        var id = Guid.NewGuid();
        await repository.AppendMessageAsync(new(profile, id, conversation, Guid.NewGuid(), JournalSpeaker.Owner, text, Now), Ct);
        return id;
    }

    [Fact]
    public async Task OwnerConfirmedEvidencePatternAndReceiptSurviveRestartAndReachMemory()
    {
        var command = BehaviorCommandFor();
        var receipt = await PutBehavior(command);
        await Restart();
        Assert.Equal(receipt, await PutBehavior(command with { CommandId = Guid.NewGuid() }));
        var pattern = await GetBehavior(receipt.PatternId);
        Assert.Equal("insufficient_evidence", pattern.Assessment.Status);
        Assert.Equal(1, pattern.Assessment.IndependentEpisodes);
        var source = Assert.Single(pattern.Evidence);
        Assert.Equal(OwnerText, source.Quote);
        Assert.Equal(receipt.ExtractionId, source.ExtractionId);
        Assert.False(source.IsStale);
        Assert.Equal(2, (await repository.ReadHistoryAsync(profile, receipt.ExtractionId, Ct)).Count);
        Assert.Single(await repository.ReadMemoryAsync(profile, conversation, Ct));
        Assert.Single(await new ReadBehaviorPatternsQuery(repository, new Clock()).ListAsync(profile, Ct));
        await Assert.ThrowsAsync<BehaviorEvidenceConflictException>(() => PutBehavior(command with { Description = "Другой факт" }));
    }

    [Fact]
    public async Task MemoryChangesInvalidateRepliesAndFenceInFlightGeneration()
    {
        var queryId = await BehaviorMessage("Что известно о прогулках?");
        JournalMessage Answer(string text) => new(profile, Guid.NewGuid(), conversation, Guid.NewGuid(),
            JournalSpeaker.Assistant, text, Now);
        var emptyEpoch = await repository.ReadMemoryEpochAsync(profile, Ct);
        var oldAnswer = Answer("До подтверждения фактов");
        Assert.NotNull(await repository.AppendReplyAsync(oldAnswer, queryId, 1, [], emptyEpoch, Ct));
        var fact = await PutBehavior(BehaviorCommandFor());
        Assert.Null(await repository.FindCurrentReplyAsync(profile, queryId, 1, Ct));
        Assert.Null((await repository.ReadFeedAsync(profile, null, null, null, 10, Ct)).Items.Single(item => item.Message.Id == queryId).SavedReply);
        Assert.Null(await repository.AppendReplyAsync(Answer("Опоздавший ответ"), queryId, 1, [], emptyEpoch, Ct));
        var epoch = await repository.ReadMemoryEpochAsync(profile, Ct);
        Assert.True(epoch > emptyEpoch);
        var current = Answer("На основе подтверждённых фактов");
        Assert.NotNull(await repository.AppendReplyAsync(current, queryId, 1, [], epoch, Ct));
        await Restart();
        Assert.Equal(current.Id, (await repository.FindCurrentReplyAsync(profile, queryId, 1, Ct))?.Id);
        var binding = Assert.Single((await GetBehavior(fact.PatternId)).Evidence);
        await PutBehavior(BehaviorCommandFor(fact.PatternId, 1, extraction: fact.ExtractionId, episode: binding.EpisodeId) with
        { Occurred = false });
        Assert.Null(await repository.FindCurrentReplyAsync(profile, queryId, 1, Ct));
        Assert.Null(await repository.AppendReplyAsync(Answer("Устаревший контекст"), queryId, 1, [], epoch, Ct));
        Assert.Equal(2, (await repository.ReadMessagesAsync(profile, conversation, Ct)).Count(message => message.Speaker == JournalSpeaker.Assistant));
    }

    [Fact]
    public async Task IndependentEpisodeThresholdAndCounterexamplesAreComputedFromStoredEvidence()
    {
        var day = BehaviorEvidenceValidation.MoscowDay(Now);
        var first = await PutBehavior(BehaviorCommandFor());
        var firstPattern = await GetBehavior(first.PatternId);
        var episode = Assert.Single(firstPattern.Evidence).EpisodeId;
        var sameMessage = await BehaviorMessage("Повторный рассказ об одной прогулке.");
        var second = await PutBehavior(BehaviorCommandFor(first.PatternId, 1, sameMessage,
            "Повторный рассказ", episode: episode));
        Assert.Equal(1, (await GetBehavior(first.PatternId)).Assessment.IndependentEpisodes);
        var thirdMessage = await BehaviorMessage("Вчера был другой эпизод.");
        var third = await PutBehavior(BehaviorCommandFor(first.PatternId, second.Revision, thirdMessage, "другой эпизод", day.AddDays(-1)));
        var fourthMessage = await BehaviorMessage("Ещё одна синтетическая прогулка.");
        var fourth = await PutBehavior(BehaviorCommandFor(first.PatternId, third.Revision, fourthMessage, "синтетическая прогулка", day.AddDays(-1)));
        var supported = await GetBehavior(first.PatternId);
        Assert.Equal("supported", supported.Assessment.Status);
        Assert.Equal(3, supported.Assessment.IndependentEpisodes);
        Assert.Equal(2, supported.Assessment.CalendarDays);
        var counter = await BehaviorMessage("Синтетический противоречащий эпизод.");
        await PutBehavior(BehaviorCommandFor(first.PatternId, fourth.Revision, counter, "противоречащий эпизод", contradicts: true));
        var disputed = await GetBehavior(first.PatternId);
        Assert.Equal("disputed", disputed.Assessment.Status);
        Assert.True(disputed.Assessment.HasContradictions);
        Assert.Equal("low", disputed.Assessment.Confidence);
    }

    [Fact]
    public async Task SourceCorrectionExcludesOldEvidenceAndExplicitReconfirmationPreservesIdentity()
    {
        var first = await PutBehavior(BehaviorCommandFor());
        var original = await GetBehavior(first.PatternId);
        await Correct(Correction());
        var stale = await GetBehavior(first.PatternId);
        Assert.True(Assert.Single(stale.Evidence).IsStale);
        Assert.Equal(0, stale.Assessment.IndependentEpisodes);
        Assert.Equal(1, Assert.Single(stale.Evidence).MessageRevision);
        Assert.Equal(2, Assert.Single(stale.Evidence).CurrentMessageRevision);
        var source = (await repository.ReadMessagesAsync(profile, conversation, Ct)).Single(message => message.Id == messageId);
        var edited = BehaviorCommandFor(first.PatternId, 1, quote: source.Text,
            episode: Assert.Single(original.Evidence).EpisodeId, extraction: first.ExtractionId, messageRevision: 2);
        var receipt = await PutBehavior(edited);
        await Restart();
        var current = await GetBehavior(first.PatternId);
        Assert.Equal(first.ExtractionId, Assert.Single(current.Evidence).ExtractionId);
        Assert.False(Assert.Single(current.Evidence).IsStale);
        Assert.Equal(1, current.Assessment.IndependentEpisodes);
        Assert.Equal(2, receipt.Revision);
        Assert.Equal(4, (await repository.ReadHistoryAsync(profile, first.ExtractionId, Ct)).Count);
        Assert.Equal(receipt, await PutBehavior(edited));
    }

    [Fact]
    public async Task WrongScopeStaleRevisionUnknownEpisodeAndNonliteralQuoteAreRefusedAtomically()
    {
        var first = await PutBehavior(BehaviorCommandFor());
        await Assert.ThrowsAsync<BehaviorEvidenceConflictException>(() => PutBehavior(BehaviorCommandFor(first.PatternId, 2)));
        await Assert.ThrowsAsync<JournalMessageRevisionConflictException>(() => PutBehavior(BehaviorCommandFor(first.PatternId, 1, messageRevision: 2)));
        await Assert.ThrowsAsync<JournalMessageNotFoundException>(() => PutBehavior(BehaviorCommandFor(first.PatternId, 1, message: Guid.NewGuid())));
        await Assert.ThrowsAsync<JournalMessageNotFoundException>(() => PutBehavior(BehaviorCommandFor() with { ProfileId = Guid.NewGuid() }));
        await Assert.ThrowsAsync<ArgumentException>(() => PutBehavior(BehaviorCommandFor(first.PatternId, 1, quote: "Не существующая цитата")));
        await Assert.ThrowsAsync<ArgumentException>(() => PutBehavior(BehaviorCommandFor(first.PatternId, 1, episode: Guid.NewGuid())));
        await Assert.ThrowsAsync<ArgumentException>(() => PutBehavior(BehaviorCommandFor(first.PatternId, 1, day: BehaviorEvidenceValidation.MoscowDay(Now).AddDays(1))));
        await Assert.ThrowsAsync<BehaviorPatternNotFoundException>(() => PutBehavior(BehaviorCommandFor(Guid.NewGuid(), 1)));
        await Assert.ThrowsAsync<BehaviorEvidenceConflictException>(() => PutBehavior(BehaviorCommandFor(first.PatternId, 1)));
        Assert.Single((await GetBehavior(first.PatternId)).Evidence);
        Assert.Single(await repository.ReadMemoryAsync(profile, conversation, Ct));
    }

    [Fact]
    public async Task FailureAfterFactWriteRollsBackEvidencePatternAndReceipt()
    {
        await using (var trigger = store.Connection.CreateCommand())
        {
            trigger.CommandText = "CREATE TRIGGER synthetic_behavior_failure BEFORE INSERT ON entities WHEN NEW.kind='journal.behavior' BEGIN SELECT RAISE(ABORT,'synthetic'); END;";
            await trigger.ExecuteNonQueryAsync(Ct);
        }
        var command = BehaviorCommandFor();
        await Assert.ThrowsAsync<SqliteException>(() => PutBehavior(command));
        Assert.Empty(await repository.ReadMemoryAsync(profile, conversation, Ct));
        Assert.Empty(await new ReadBehaviorPatternsQuery(repository, new Clock()).ListAsync(profile, Ct));
        await using (var drop = store.Connection.CreateCommand())
        {
            drop.CommandText = "DROP TRIGGER synthetic_behavior_failure;";
            await drop.ExecuteNonQueryAsync(Ct);
        }
        await PutBehavior(command);
        Assert.Single(await repository.ReadMemoryAsync(profile, conversation, Ct));
    }

    [Fact]
    public async Task ConcurrentRequestsThroughTheProfileWriterCreateOnlyOneFact()
    {
        var secondRepository = new LifeTracker.Journal.Infrastructure.SqliteJournalRepository(store);
        var command = BehaviorCommandFor();
        var receipts = await Task.WhenAll(PutBehavior(command),
            new PutBehaviorEvidenceHandler(secondRepository, new Clock()).ExecuteAsync(command with { CommandId = Guid.NewGuid() }, Ct));
        Assert.Equal(receipts[0], receipts[1]);
        Assert.Single((await GetBehavior(receipts[0].PatternId)).Evidence);
        Assert.Single(await repository.ReadMemoryAsync(profile, conversation, Ct));
        Assert.Single(await repository.SearchMemoryAsync(profile, "Прогулка", ct: Ct));
    }

    [Fact]
    public async Task AssistantTextAndAmbiguousQuotesCannotBecomeOwnerEvidence()
    {
        var assistant = Guid.NewGuid();
        await repository.AppendMessageAsync(new(profile, assistant, conversation, Guid.NewGuid(), JournalSpeaker.Assistant, OwnerText, Now), Ct);
        await Assert.ThrowsAsync<JournalMessageNotFoundException>(() => PutBehavior(BehaviorCommandFor(message: assistant)));
        var repeated = await BehaviorMessage("повтор повтор");
        await Assert.ThrowsAsync<ArgumentException>(() => PutBehavior(BehaviorCommandFor(message: repeated, quote: "повтор")));
        Assert.Empty(await repository.ReadMemoryAsync(profile, conversation, Ct));
    }
}
