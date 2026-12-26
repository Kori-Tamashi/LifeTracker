using LifeTracker.Journal.Application;
using LifeTracker.Journal.Domain;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests
{
    [Fact]
    public async Task HandlerSuppliesAcceptedMemoryAndSavesTheReply()
    {
        var proposal = Proposal();
        await repository.SaveProposalAsync(proposal, Ct);
        await Decide(Review(proposal));
        await repository.SaveProposalAsync(Proposal(), Ct);
        var generator = new ReplyGenerator((request, _) =>
        {
            Assert.Equal(OwnerText, request.OwnerText);
            Assert.Equal(proposal.Id, Assert.Single(request.Memory).ExtractionId);
            return Task.FromResult("Synthetic reply");
        });
        var handler = new GenerateJournalReplyHandler(repository, repository, generator, new Clock());

        var reply = Assert.IsType<JournalMessage>(await handler.ExecuteAsync(profile, messageId, 1, Ct));
        Assert.Equal(conversation, reply.ConversationId);
        Assert.Equal("Synthetic reply", reply.Text);
        Assert.Contains(await repository.ReadMessagesAsync(profile, conversation, Ct), message => message.Id == reply.Id);
    }

    [Fact]
    public async Task HandlerDiscardsReplyIfSourceChangesDuringGeneration()
    {
        var generator = new ReplyGenerator(async (_, _) =>
        {
            await Correct(Correction());
            return "Late synthetic reply";
        });
        var handler = new GenerateJournalReplyHandler(repository, repository, generator, new Clock());

        Assert.Null(await handler.ExecuteAsync(profile, messageId, 1, Ct));
        Assert.DoesNotContain(await repository.ReadMessagesAsync(profile, conversation, Ct),
            message => message.Speaker == JournalSpeaker.Assistant);
    }

    [Fact]
    public async Task HandlerDiscardsReplyIfAcceptedMemoryChangesDuringGeneration()
    {
        var memoryMessage = Guid.NewGuid();
        var memorySource = Guid.NewGuid();
        await repository.AppendMessageAsync(
            new(profile, memoryMessage, conversation, memorySource, JournalSpeaker.Owner, OwnerText, Now), Ct);
        var proposal = Proposal(Candidate(message: memoryMessage), source: memorySource);
        await repository.SaveProposalAsync(proposal, Ct);
        await Decide(Review(proposal));

        var generator = new ReplyGenerator(async (request, _) =>
        {
            Assert.Equal(proposal.Id, Assert.Single(request.Memory).ExtractionId);
            await Correct(Correction() with { MessageId = memoryMessage });
            return "Reply based on the prior memory";
        });
        var handler = new GenerateJournalReplyHandler(repository, repository, generator, new Clock());

        Assert.Null(await handler.ExecuteAsync(profile, messageId, 1, Ct));
        Assert.DoesNotContain(await repository.ReadMessagesAsync(profile, conversation, Ct),
            message => message.Speaker == JournalSpeaker.Assistant);
    }

    private sealed class ReplyGenerator(Func<JournalReplyRequest, CancellationToken, Task<string>> generate) : IJournalReplyGenerator
    {
        public Task<string> GenerateAsync(JournalReplyRequest request, CancellationToken ct) => generate(request, ct);
    }
}
