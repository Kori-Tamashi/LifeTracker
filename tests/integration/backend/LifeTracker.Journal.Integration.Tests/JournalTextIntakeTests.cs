using LifeTracker.Journal.Application;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests
{
    private AcceptJournalTextCommand TextCommand(Guid? conversationId = null) =>
        new(profile, Guid.NewGuid(), "synthetic-text-key", conversationId, "Synthetic text intake.");
    private Task<JournalTextReceipt> Accept(AcceptJournalTextCommand command) => new AcceptJournalTextHandler(repository, new Clock()).ExecuteAsync(command, Ct);

    private async Task<int> CountEntities(string kind)
    {
        await using var sql = store.Connection.CreateCommand();
        sql.CommandText = "SELECT COUNT(*) FROM entities WHERE profile_id=$p AND kind=$kind;";
        sql.Parameters.AddWithValue("$p", profile.ToString("D"));
        sql.Parameters.AddWithValue("$kind", kind);
        return Convert.ToInt32(await sql.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task IntakeReplayCreatesOneConversationAndSourceEventCanSupplyExtraction()
    {
        var command = TextCommand();
        var first = await Accept(command);
        await Restart();
        Assert.Equal(first, await Accept(command with { CommandId = Guid.NewGuid() }));
        Assert.Equal(2, await CountEntities("journal.conversation")); // Includes the fixture conversation.
        Assert.Equal(2, await CountEntities("journal.message"));
        var message = (await repository.FindMessageAsync(profile, first.MessageId, Ct))!;
        var evidence = new EvidenceSpan(profile, first.ConversationId, message.Id, 1, message.Text, 0, message.Text.Length);
        var proposal = ExtractionRevision.Propose(profile, Guid.NewGuid(), first.ConversationId, message.SourceEventId,
            "synthetic-model-v1", [new(Guid.NewGuid(), ExtractionKind.Event, "Synthetic event", ClaimSubject.Owner, ClaimPolarity.Affirmed, evidence)], Now);
        await repository.SaveProposalAsync(proposal, Ct);
        Assert.Single(await repository.ReadHistoryAsync(profile, proposal.Id, Ct));
        await Assert.ThrowsAsync<JournalTextIdempotencyConflictException>(() => Accept(command with { ConversationId = first.ConversationId }));
    }

    [Fact]
    public async Task FinalReceiptCollisionRollsBackNewConversationMessageAndSourceEvent()
    {
        var command = TextCommand() with { CommandId = sourceEvent };
        await Assert.ThrowsAsync<JournalTextIdempotencyConflictException>(() => Accept(command));
        Assert.Equal(1, await CountEntities("journal.conversation"));
        Assert.Equal(1, await CountEntities("journal.message"));
        Assert.Null(await repository.FindTextReceiptAsync(profile, command.IdempotencyKey, JournalTextValidation.Fingerprint(command), Ct));
        Assert.Equal(1, (await Accept(command with { CommandId = Guid.NewGuid() })).Revision);
    }

    [Fact]
    public async Task DirectCommitCannotForgeRolePayloadOrProfileAndCancellationDoesNotWrite()
    {
        var command = TextCommand(conversation);
        var message = new JournalMessage(profile, Guid.NewGuid(), conversation, Guid.NewGuid(), JournalSpeaker.Assistant, command.Text, Now);
        await Assert.ThrowsAsync<ArgumentException>(() => repository.AcceptTextAsync(new(command, JournalTextValidation.Fingerprint(command), null, message), Ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AcceptJournalTextHandler(repository, new Clock()).ExecuteAsync(command, new CancellationToken(true)));
        await Assert.ThrowsAsync<JournalMessageNotFoundException>(() => Accept(TextCommand(Guid.NewGuid())));
        await Assert.ThrowsAsync<JournalMessageNotFoundException>(() => Accept(command with { ProfileId = Guid.NewGuid() }));
        Assert.Equal(1, await CountEntities("journal.message"));
        Assert.Null(await repository.FindMessageAsync(Guid.NewGuid(), messageId, Ct));
    }

    [Fact]
    public async Task ReadReturnsCurrentCorrectionWhileOriginalIntakeReceiptIsStable()
    {
        var command = TextCommand(conversation);
        var receipt = await Accept(command);
        await Correct(new(profile, Guid.NewGuid(), "synthetic-intake-correction", receipt.MessageId, 1, "Corrected synthetic text."));
        var current = await new GetJournalMessageQuery(repository).ExecuteAsync(profile, receipt.MessageId, Ct);
        Assert.Equal(2, current.Revision);
        Assert.Equal("Corrected synthetic text.", current.Text);
        Assert.Equal(receipt, await Accept(command));
        await Assert.ThrowsAsync<JournalMessageNotFoundException>(() => new GetJournalMessageQuery(repository).ExecuteAsync(Guid.NewGuid(), receipt.MessageId, Ct));
    }

    [Fact]
    public async Task MalformedUnicodeAndOversizedTextCannotEnterAnyMessageRevision()
    {
        Assert.Throws<ArgumentException>(() => new JournalMessage(profile, Guid.NewGuid(), conversation, Guid.NewGuid(), JournalSpeaker.Owner, "\ud800", Now));
        await Assert.ThrowsAsync<ArgumentException>(() => Accept(TextCommand() with { Text = new string('x', 20001) }));
        var original = (await repository.FindMessageAsync(profile, messageId, Ct))!;
        Assert.Throws<ArgumentException>(() => original.CorrectText(1, new string('x', 20001)));
        Assert.Equal(1, await CountEntities("journal.message"));
    }
}
