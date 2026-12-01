using LifeTracker.Infrastructure.Shared;
using LifeTracker.Journal.Application;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;
using LifeTracker.Journal.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests
{
    private CorrectJournalMessageCommand Correction(string text = "Synthetic owner stayed home.") =>
        new(profile, Guid.NewGuid(), "synthetic-correction-key", messageId, 1, text);
    private Task<MessageCorrectionReceipt> Correct(CorrectJournalMessageCommand command) =>
        new CorrectJournalMessageHandler(repository, new Clock()).ExecuteAsync(command, Ct);

    [Fact]
    public async Task CorrectionInvalidatesAcceptedPendingAndRejectedButKeepsHistoricalEvidence()
    {
        var accepted = Proposal(auto: true);
        var pending = Proposal();
        var rejected = Proposal();
        foreach (var proposal in new[] { accepted, pending, rejected }) { await repository.SaveProposalAsync(proposal, Ct); }
        await Decide(Review(rejected, decision: ExtractionDecision.Reject));
        var receipt = await Correct(Correction());
        Assert.Equal(3, receipt.InvalidatedExtractionIds.Count);
        await Restart();
        Assert.Empty(await repository.ReadMemoryAsync(profile, conversation, Ct));
        var messages = await repository.ReadMessageHistoryAsync(profile, messageId, Ct);
        Assert.Equal(new[] { 1, 2 }, messages.Select(m => m.Revision));
        Assert.Equal(OwnerText, messages[0].Text);
        Assert.Equal(Correction().Text, messages[1].Text);
        Assert.Equal(messages[0].RecordedAt, messages[1].RecordedAt);
        var history = await repository.ReadHistoryAsync(profile, accepted.Id, Ct);
        Assert.True(history[0].EligibleForMemory);
        Assert.True(history[1].IsStale);
        await repository.SaveProposalAsync(accepted, Ct);
        Assert.Equal(2, (await repository.ReadHistoryAsync(profile, accepted.Id, Ct)).Count);
        Assert.Equal(OwnerText, history[1].Candidates[0].Evidence.Quote);
        Assert.Equal(ExtractionAcceptance.Rejected, (await repository.FindAsync(profile, rejected.Id, Ct))!.Acceptance);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Decide(Review(pending)));
    }

    [Fact]
    public async Task CorrectionRetryAfterRestartReturnsReceiptAndConflictingPayloadCannotOverwrite()
    {
        await repository.SaveProposalAsync(Proposal(auto: true), Ct);
        var command = Correction();
        var first = await Correct(command);
        await Restart();
        var replay = await Correct(command with { CommandId = Guid.NewGuid() });
        Assert.Equal(first.CommandId, replay.CommandId);
        Assert.Equal(first.Revision, replay.Revision);
        Assert.Equal(first.InvalidatedExtractionIds, replay.InvalidatedExtractionIds);
        await Assert.ThrowsAsync<JournalTextIdempotencyConflictException>(() => Correct(command with { Text = "Different correction." }));
        Assert.Equal(2, (await repository.ReadMessageHistoryAsync(profile, messageId, Ct)).Count);
    }

    [Fact]
    public async Task CorrectionReceiptFailureRollsBackMessageAndEveryDependentRevision()
    {
        var a = Proposal(auto: true);
        var b = Proposal();
        await repository.SaveProposalAsync(a, Ct);
        await repository.SaveProposalAsync(b, Ct);
        await Assert.ThrowsAsync<SqliteException>(() => Correct(Correction() with { CommandId = sourceEvent }));
        Assert.Single(await repository.ReadMessageHistoryAsync(profile, messageId, Ct));
        Assert.Single(await repository.ReadHistoryAsync(profile, a.Id, Ct));
        Assert.Single(await repository.ReadHistoryAsync(profile, b.Id, Ct));
        Assert.Single(await repository.ReadMemoryAsync(profile, conversation, Ct));
        Assert.Equal(2, (await Correct(Correction())).Revision);
    }

    [Fact]
    public async Task InvalidScopeAssistantBlankNoopAndStaleExpectedRevisionCannotWrite()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Correct(Correction() with { ProfileId = Guid.NewGuid() }));
        await Assert.ThrowsAsync<ArgumentException>(() => Correct(Correction(" ")));
        await Assert.ThrowsAsync<ArgumentException>(() => Correct(Correction(OwnerText)));
        await Assert.ThrowsAsync<JournalMessageRevisionConflictException>(() => Correct(Correction() with { ExpectedRevision = 2 }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new CorrectJournalMessageHandler(repository, new Clock())
            .ExecuteAsync(Correction(), new CancellationToken(true)));
        var assistant = Guid.NewGuid();
        await repository.AppendMessageAsync(new(profile, assistant, conversation, Guid.NewGuid(), JournalSpeaker.Assistant, "Synthetic reply.", Now), Ct);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Correct(Correction() with { MessageId = assistant }));
        Assert.Single(await repository.ReadMessageHistoryAsync(profile, messageId, Ct));
        Assert.Single(await repository.ReadMessageHistoryAsync(profile, assistant, Ct));
        Assert.Empty(await repository.ReadMessageHistoryAsync(Guid.NewGuid(), messageId, Ct));
    }

    [Fact]
    public async Task ConcurrentIdenticalCorrectionsHaveOneDurableOutcome()
    {
        var proposal = Proposal(auto: true);
        await repository.SaveProposalAsync(proposal, Ct);
        var command = Correction();
        var results = await Task.WhenAll(Task.Run(() => Correct(command), Ct), Task.Run(() => Correct(command with { CommandId = Guid.NewGuid() }), Ct));
        Assert.Equal(results[0].CommandId, results[1].CommandId);
        Assert.Equal(results[0].InvalidatedExtractionIds, results[1].InvalidatedExtractionIds);
        Assert.Equal(2, (await repository.ReadMessageHistoryAsync(profile, messageId, Ct)).Count);
        Assert.Equal(2, (await repository.ReadHistoryAsync(profile, proposal.Id, Ct)).Count);
    }

    [Fact]
    public async Task ChangingInputInvalidatesEvenWhenOnlyAnotherMessageWasQuotedAndOldInputCannotBeResubmitted()
    {
        var otherMessage = Guid.NewGuid();
        var otherEvent = Guid.NewGuid();
        await repository.AppendMessageAsync(new(profile, otherMessage, conversation, otherEvent, JournalSpeaker.Owner, OwnerText, Now), Ct);
        var dependent = Proposal(Candidate(message: otherMessage), auto: true);
        var independent = Proposal(Candidate(message: otherMessage), source: otherEvent, auto: true);
        await repository.SaveProposalAsync(dependent, Ct);
        await repository.SaveProposalAsync(independent, Ct);
        await Correct(Correction());
        Assert.True((await repository.FindAsync(profile, dependent.Id, Ct))!.IsStale);
        Assert.Equal(independent.Id, Assert.Single(await repository.ReadMemoryAsync(profile, conversation, Ct)).Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.SaveProposalAsync(Proposal(Candidate(message: otherMessage)), Ct));
        var revised = ExtractionRevision.Propose(profile, Guid.NewGuid(), conversation, sourceEvent, "synthetic-model-v1",
            [Candidate(message: otherMessage)], Now, inputMessageRevision: 2);
        await repository.SaveProposalAsync(revised, Ct);
        Assert.Equal(2, (await repository.FindAsync(profile, revised.Id, Ct))!.InputMessageRevision);
        await Decide(Review(revised));
        Assert.Equal(2, (await repository.ReadMemoryAsync(profile, conversation, Ct)).Count);
    }

    [Fact]
    public async Task ChangingQuotedMessageInvalidatesOtherInputButDoesNotRepeatedlyVersionAlreadyStaleExtraction()
    {
        var otherMessage = Guid.NewGuid();
        var otherEvent = Guid.NewGuid();
        await repository.AppendMessageAsync(new(profile, otherMessage, conversation, otherEvent, JournalSpeaker.Owner, OwnerText, Now), Ct);
        var proposal = Proposal(source: otherEvent, auto: true);
        await repository.SaveProposalAsync(proposal, Ct);
        await Correct(Correction());
        await Correct(Correction("Synthetic second correction.") with { ExpectedRevision = 2, IdempotencyKey = "synthetic-second-key" });
        Assert.Equal(3, (await repository.ReadMessageHistoryAsync(profile, messageId, Ct)).Count);
        Assert.Equal(2, (await repository.ReadHistoryAsync(profile, proposal.Id, Ct)).Count);
        Assert.Empty(await repository.ReadMemoryAsync(profile, conversation, Ct));
    }

    [Fact]
    public async Task FormatOneExtractionSupportsReadRetryAndCorrectionWhileFormatTwoRequiresInputRevision()
    {
        var legacy = Proposal(auto: true);
        await repository.SaveProposalAsync(legacy, Ct);
        await using (var sql = store.Connection.CreateCommand())
        {
            sql.CommandText = "UPDATE revisions SET body_json=json_remove(json_set(body_json,'$.Format',1),'$.InputMessageRevision') WHERE profile_id=$p AND entity_id=$id;";
            sql.Parameters.AddWithValue("$p", profile.ToString("D"));
            sql.Parameters.AddWithValue("$id", legacy.Id.ToString("D"));
            await sql.ExecuteNonQueryAsync(Ct);
        }
        await Restart();
        await repository.SaveProposalAsync(legacy, Ct);
        Assert.Single(await repository.ReadMemoryAsync(profile, conversation, Ct));
        await Correct(Correction());
        Assert.True((await repository.FindAsync(profile, legacy.Id, Ct))!.IsStale);
        await using (var sql = store.Connection.CreateCommand())
        {
            sql.CommandText = "UPDATE revisions SET body_json=json_remove(body_json,'$.InputMessageRevision') WHERE profile_id=$p AND entity_id=$id AND revision=2;";
            sql.Parameters.AddWithValue("$p", profile.ToString("D"));
            sql.Parameters.AddWithValue("$id", legacy.Id.ToString("D"));
            await sql.ExecuteNonQueryAsync(Ct);
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => repository.FindAsync(profile, legacy.Id, Ct));
    }

    [Fact]
    public async Task CorrectionAndReviewRaceCannotLeaveOldEvidenceInMemory()
    {
        var proposal = Proposal();
        await repository.SaveProposalAsync(proposal, Ct);
        var review = Task.Run(async () => await Record.ExceptionAsync(() => Decide(Review(proposal))), Ct);
        await Task.Run(() => Correct(Correction()), Ct);
        var error = await review;
        Assert.True(error is null or InvalidOperationException);
        Assert.True((await repository.FindAsync(profile, proposal.Id, Ct))!.IsStale);
        Assert.Empty(await repository.ReadMemoryAsync(profile, conversation, Ct));
    }

    [Fact]
    public async Task BackupRestorePreservesCorrectionAndOriginalQuotes()
    {
        var proposal = Proposal(auto: true);
        await repository.SaveProposalAsync(proposal, Ct);
        await Correct(Correction());
        await ProfileCredential.LoadOrCreateAsync(ProfileRoot, true, Ct);
        await store.DisposeAsync();
        var backup = Path.Combine(root, "corrected-backup");
        var restored = Path.Combine(root, "corrected-restored");
        await OfflineProfileBackup.CreateAsync(ProfileRoot, backup, Ct);
        await OfflineProfileBackup.RestoreAsync(backup, restored, Ct);
        store = await SqliteStore.OpenExistingAsync(restored, Ct);
        repository = new(store);
        Assert.Equal(2, (await repository.ReadMessageHistoryAsync(profile, messageId, Ct)).Count);
        Assert.Equal(OwnerText, (await repository.ReadHistoryAsync(profile, proposal.Id, Ct))[0].Candidates[0].Evidence.Quote);
        Assert.Empty(await repository.ReadMemoryAsync(profile, conversation, Ct));
    }
}
