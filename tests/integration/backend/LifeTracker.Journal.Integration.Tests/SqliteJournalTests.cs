using LifeTracker.Application.Abstractions;
using LifeTracker.Infrastructure.Shared;
using LifeTracker.Journal.Application;
using LifeTracker.Journal.Domain;
using LifeTracker.Journal.Infrastructure;
using LifeTracker.Testing;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lifetracker-journal-synthetic-" + Guid.NewGuid().ToString("N"));
    private readonly Guid profile = Guid.NewGuid();
    private readonly Guid conversation = Guid.NewGuid();
    private readonly Guid messageId = Guid.NewGuid();
    private readonly Guid sourceEvent = Guid.NewGuid();
    private SqliteStore store = null!;
    private SqliteJournalRepository repository = null!;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static DateTimeOffset Now => JournalSamples.Now;
    private string ProfileRoot => Path.Combine(root, "profile");
    private const string OwnerText = "Synthetic owner went for a walk.";
    private sealed class Clock : IUtcClock { public DateTimeOffset UtcNow => Now; }

    public async ValueTask InitializeAsync()
    {
        store = await SqliteStore.CreateAsync(ProfileRoot, Ct);
        repository = new(store);
        await using var command = store.Connection.CreateCommand();
        command.CommandText = "INSERT INTO profiles(id) VALUES($id);";
        command.Parameters.AddWithValue("$id", profile.ToString("D"));
        await command.ExecuteNonQueryAsync(Ct);
        await repository.SaveConversationAsync(new(profile, conversation, "Synthetic conversation", Now), Ct);
        await repository.AppendMessageAsync(new(profile, messageId, conversation, sourceEvent, JournalSpeaker.Owner, OwnerText, Now), Ct);
    }
    public async ValueTask DisposeAsync()
    {
        await store.DisposeAsync();
        if (Directory.Exists(root)) { Directory.Delete(root, true); }
    }
    private ExtractionCandidate Candidate(string text = OwnerText, Guid? message = null) => new(Guid.NewGuid(), ExtractionKind.Hypothesis,
        "Synthetic inference", ClaimSubject.Owner, ClaimPolarity.Uncertain,
        new(profile, conversation, message ?? messageId, 1, text, 0, text.Length));
    private ExtractionRevision Proposal(ExtractionCandidate? candidate = null, Guid? source = null, bool auto = false) =>
        ExtractionRevision.Propose(profile, Guid.NewGuid(), conversation, source ?? sourceEvent, "synthetic-model-v1", [candidate ?? Candidate()], Now, auto);
    private ReviewExtractionCommand Review(ExtractionRevision p, string key = "synthetic-review-key", Guid? command = null,
        ExtractionDecision decision = ExtractionDecision.Confirm) => new(profile, command ?? Guid.NewGuid(), key, p.Id, 1, decision);
    private Task<ExtractionReviewReceipt> Decide(ReviewExtractionCommand command) => new ReviewExtractionHandler(repository, new Clock()).ExecuteAsync(command, Ct);
    private async Task Restart()
    {
        await store.DisposeAsync();
        store = await SqliteStore.OpenExistingAsync(ProfileRoot, Ct);
        repository = new(store);
    }

    [Fact]
    public async Task ConversationMessagesReviewAndReceiptSurviveRestart()
    {
        var proposal = Proposal();
        await repository.SaveProposalAsync(proposal, Ct);
        Assert.Empty(await repository.ReadMemoryAsync(profile, conversation, Ct));
        var command = Review(proposal);
        var first = await Decide(command);
        await Restart();
        Assert.Equal(OwnerText, Assert.Single(await repository.ReadMessagesAsync(profile, conversation, Ct)).Text);
        var accepted = Assert.Single(await repository.ReadMemoryAsync(profile, conversation, Ct));
        Assert.Equal(ExtractionKind.Hypothesis, accepted.Candidates[0].Kind);
        Assert.Equal(ClaimPolarity.Uncertain, accepted.Candidates[0].Polarity);
        Assert.Equal(OwnerText, accepted.Candidates[0].Evidence.Quote);
        Assert.Equal(first, await Decide(command with { CommandId = Guid.NewGuid() }));
        var history = await repository.ReadHistoryAsync(profile, proposal.Id, Ct);
        Assert.Equal(2, history.Count);
        Assert.Equal(ExtractionAcceptance.Pending, history[0].Acceptance);
        Assert.Equal(ExtractionAcceptance.Accepted, history[1].Acceptance);
    }

    [Fact]
    public async Task InitialIdentityRetryDoesNotDuplicateOrOverwrite()
    {
        await repository.SaveConversationAsync(new(profile, conversation, "Synthetic conversation", Now), Ct);
        await repository.AppendMessageAsync(new(profile, messageId, conversation, sourceEvent, JournalSpeaker.Owner, OwnerText, Now), Ct);
        Assert.Single(await repository.ReadMessagesAsync(profile, conversation, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.AppendMessageAsync(
            new(profile, messageId, conversation, sourceEvent, JournalSpeaker.Owner, "Changed", Now), Ct));
        var proposal = Proposal();
        await repository.SaveProposalAsync(proposal, Ct);
        await Decide(Review(proposal));
        await repository.SaveProposalAsync(proposal, Ct);
        Assert.Equal(2, (await repository.ReadHistoryAsync(profile, proposal.Id, Ct)).Count);
    }

    [Fact]
    public async Task FakeQuoteAssistantAndMissingEventCannotBecomeEvidence()
    {
        var forged = Proposal(Candidate("Not the stored source."));
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.SaveProposalAsync(forged, Ct));
        Assert.Null(await repository.FindAsync(profile, forged.Id, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.SaveProposalAsync(Proposal(source: Guid.NewGuid()), Ct));
        var assistantId = Guid.NewGuid();
        var assistantEvent = Guid.NewGuid();
        await repository.AppendMessageAsync(new(profile, assistantId, conversation, assistantEvent, JournalSpeaker.Assistant, OwnerText, Now), Ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.SaveProposalAsync(Proposal(Candidate(message: assistantId), assistantEvent), Ct));
    }

    [Fact]
    public async Task RejectedAndOtherProfileRecordsNeverEnterMemory()
    {
        var proposal = Proposal();
        await repository.SaveProposalAsync(proposal, Ct);
        await Decide(Review(proposal, decision: ExtractionDecision.Reject));
        Assert.Empty(await repository.ReadMemoryAsync(profile, conversation, Ct));
        Assert.Null(await repository.FindAsync(Guid.NewGuid(), proposal.Id, Ct));
        Assert.Empty(await repository.ReadHistoryAsync(Guid.NewGuid(), proposal.Id, Ct));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => repository.ReadMessagesAsync(Guid.NewGuid(), conversation, Ct));
    }

    [Fact]
    public async Task ReceiptFailureRollsBackPointerHistoryAndThenAllowsRetry()
    {
        var proposal = Proposal();
        await repository.SaveProposalAsync(proposal, Ct);
        // Existing source-event PK collision occurs after the new revision has been inserted.
        await Assert.ThrowsAsync<SqliteException>(() => Decide(Review(proposal, command: sourceEvent)));
        Assert.Equal(1, (await repository.FindAsync(profile, proposal.Id, Ct))!.Revision);
        Assert.Single(await repository.ReadHistoryAsync(profile, proposal.Id, Ct));
        Assert.Empty(await repository.ReadMemoryAsync(profile, conversation, Ct));
        Assert.Equal(2, (await Decide(Review(proposal))).Revision);
    }

    [Fact]
    public async Task ConcurrentIdenticalReviewsReturnOneDurableReceipt()
    {
        var proposal = Proposal();
        await repository.SaveProposalAsync(proposal, Ct);
        var first = Review(proposal);
        var second = first with { CommandId = Guid.NewGuid() };
        var results = await Task.WhenAll(Task.Run(() => Decide(first), Ct), Task.Run(() => Decide(second), Ct));
        Assert.Equal(results[0], results[1]);
        Assert.Equal(2, (await repository.ReadHistoryAsync(profile, proposal.Id, Ct)).Count);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Decide(first with { Decision = ExtractionDecision.Reject }));
    }

    [Fact]
    public async Task EditRevalidatesQuotesAndCancellationCannotAppend()
    {
        var proposal = Proposal();
        await repository.SaveProposalAsync(proposal, Ct);
        var edit = Review(proposal, decision: ExtractionDecision.Edit) with { EditedCandidates = [Candidate("Forged quote")] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => Decide(edit));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.CommitAsync(new(profile, "cancel-key", "synthetic",
            1, proposal.Decide(1, ExtractionDecision.Confirm, Now), new(Guid.NewGuid(), proposal.Id, 2, ExtractionAcceptance.Accepted)), new CancellationToken(true)));
        Assert.Single(await repository.ReadHistoryAsync(profile, proposal.Id, Ct));
        var valid = edit with { EditedCandidates = [Candidate()] };
        Assert.Equal(2, (await Decide(valid)).Revision);
    }

    [Fact]
    public async Task SnapshotRestorePreservesAcceptedJournalAndMessages()
    {
        var proposal = Proposal(auto: true);
        await repository.SaveProposalAsync(proposal, Ct);
        await ProfileCredential.LoadOrCreateAsync(ProfileRoot, true, Ct);
        await store.DisposeAsync();
        var backup = Path.Combine(root, "backup");
        var restored = Path.Combine(root, "restored");
        await OfflineProfileBackup.CreateAsync(ProfileRoot, backup, Ct);
        await OfflineProfileBackup.RestoreAsync(backup, restored, Ct);
        store = await SqliteStore.OpenExistingAsync(restored, Ct);
        repository = new(store);
        Assert.Single(await repository.ReadMessagesAsync(profile, conversation, Ct));
        Assert.True(Assert.Single(await repository.ReadMemoryAsync(profile, conversation, Ct)).EligibleForMemory);
    }

    [Fact]
    public async Task UnknownEnvelopeVersionFailsClosed()
    {
        var proposal = Proposal();
        await repository.SaveProposalAsync(proposal, Ct);
        await using var command = store.Connection.CreateCommand();
        command.CommandText = "UPDATE revisions SET body_json=json_set(body_json,'$.Format',99) WHERE profile_id=$p AND entity_id=$id;";
        command.Parameters.AddWithValue("$p", profile.ToString("D"));
        command.Parameters.AddWithValue("$id", proposal.Id.ToString("D"));
        await command.ExecuteNonQueryAsync(Ct);
        await Assert.ThrowsAsync<InvalidDataException>(() => repository.FindAsync(profile, proposal.Id, Ct));
    }
    [Fact]
    public async Task OtherConversationCannotSupplyInputEventOrEvidence()
    {
        var other = Guid.NewGuid();
        var otherMessage = Guid.NewGuid();
        var otherEvent = Guid.NewGuid();
        await repository.SaveConversationAsync(new(profile, other, "Other synthetic conversation", Now), Ct);
        await repository.AppendMessageAsync(new(profile, otherMessage, other, otherEvent, JournalSpeaker.Owner, OwnerText, Now), Ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.SaveProposalAsync(Proposal(source: otherEvent), Ct));
        var forged = Proposal(Candidate(message: otherMessage));
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.SaveProposalAsync(forged, Ct));
        Assert.Null(await repository.FindAsync(profile, forged.Id, Ct));
    }

    [Fact]
    public async Task DirectCommitCannotChangeExtractionLineage()
    {
        var p = Proposal();
        await repository.SaveProposalAsync(p, Ct);
        var forged = ExtractionRevision.Rehydrate(profile, p.Id, conversation, Guid.NewGuid(), p.ModelManifestId,
            2, Now, ExtractionAcceptance.Accepted, ExtractionReviewKind.Confirmed, false, p.Candidates);
        var commit = new ExtractionReviewCommit(profile, "synthetic-forged-key", "synthetic", 1, forged,
            new(Guid.NewGuid(), p.Id, 2, ExtractionAcceptance.Accepted));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.CommitAsync(commit, Ct));
        Assert.Single(await repository.ReadHistoryAsync(profile, p.Id, Ct));
        Assert.Equal(ExtractionAcceptance.Pending, (await repository.FindAsync(profile, p.Id, Ct))!.Acceptance);
    }

    private sealed class ReviewReceiptGap(SqliteJournalRepository inner, ReviewExtractionCommand concurrent) : IExtractionReviewRepository
    {
        private bool first = true;
        public ExtractionReviewReceipt? ConcurrentReceipt { get; private set; }
        public async Task<ExtractionReviewReceipt?> FindReceiptAsync(Guid profileId, Guid extractionId, string key, string fingerprint, CancellationToken ct)
        {
            var existing = await inner.FindReceiptAsync(profileId, extractionId, key, fingerprint, ct);
            if (first)
            {
                first = false;
                ConcurrentReceipt = await new ReviewExtractionHandler(inner, new Clock()).ExecuteAsync(concurrent, ct);
            }
            return existing;
        }
        public Task<ExtractionRevision?> FindAsync(Guid profileId, Guid extractionId, CancellationToken ct) => inner.FindAsync(profileId, extractionId, ct);
        public Task<ExtractionReviewReceipt> CommitAsync(ExtractionReviewCommit commit, CancellationToken ct) => inner.CommitAsync(commit, ct);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommitBetweenReceiptLookupAndEntityReadReturnsReplayOrSemanticConflict(bool differentDecision)
    {
        var proposal = Proposal();
        await repository.SaveProposalAsync(proposal, Ct);
        var command = Review(proposal);
        var concurrent = command with { CommandId = Guid.NewGuid(), Decision = differentDecision ? ExtractionDecision.Reject : command.Decision };
        var gap = new ReviewReceiptGap(repository, concurrent);
        var handler = new ReviewExtractionHandler(gap, new Clock());
        if (differentDecision)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => handler.ExecuteAsync(command, Ct));
            Assert.Equal(ExtractionAcceptance.Rejected, (await repository.FindAsync(profile, proposal.Id, Ct))!.Acceptance);
        }
        else
        {
            Assert.Equal(await handler.ExecuteAsync(command, Ct), gap.ConcurrentReceipt);
        }
        Assert.Equal(2, (await repository.ReadHistoryAsync(profile, proposal.Id, Ct)).Count);
    }

}
