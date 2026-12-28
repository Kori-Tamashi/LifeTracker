using LifeTracker.Journal.Domain;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests
{
    [Fact]
    public async Task ReplyReplayReturnsTheSameMessageAfterRestart()
    {
        var initial = await repository.ReadFeedAsync(profile, null, null, null, 10, Ct);
        var first = Reply("First synthetic answer");
        Assert.Equal(first, await repository.AppendReplyAsync(first, messageId, 1, [], 0, Ct));
        await Restart();
        Assert.Equal(first, await repository.FindCurrentReplyAsync(profile, messageId, 1, Ct));

        var page = await repository.ReadFeedAsync(profile, null, null, null, 10, Ct);
        Assert.Equal(first.Id, Assert.Single(page.Items).SavedReply?.Id);
        var oldPage = await repository.ReadFeedAsync(profile, initial.Watermark, null, null, 10, Ct);
        Assert.Null(Assert.Single(oldPage.Items).SavedReply);
        var retry = Reply("Regenerated synthetic answer");
        Assert.Equal(first, await repository.AppendReplyAsync(retry, messageId, 1, [], 0, Ct));
        var messages = await repository.ReadMessagesAsync(profile, conversation, Ct);
        Assert.Equal(first.Id, Assert.Single(messages, message => message.Speaker == JournalSpeaker.Assistant).Id);
        await Correct(Correction());
        Assert.Null(await repository.FindCurrentReplyAsync(profile, messageId, 1, Ct));
        Assert.Null(await repository.FindCurrentReplyAsync(profile, messageId, 2, Ct));
        var updated = await repository.ReadFeedAsync(profile, null, null, null, 10, Ct);
        Assert.Null(Assert.Single(updated.Items).SavedReply);
    }

    [Fact]
    public async Task ReplyToReplacedOrForeignMessageIsNotSaved()
    {
        await Correct(Correction());
        Assert.Null(await repository.AppendReplyAsync(Reply("Late answer"), messageId, 1, [], 0, Ct));
        Assert.Null(await repository.AppendReplyAsync(Reply("Wrong message"), Guid.NewGuid(), 2, [], 0, Ct));

        var otherConversation = Guid.NewGuid();
        await repository.SaveConversationAsync(new(profile, otherConversation, "Second conversation", Now), Ct);
        var misplaced = new JournalMessage(profile, Guid.NewGuid(), otherConversation, Guid.NewGuid(),
            JournalSpeaker.Assistant, "Wrong conversation", Now);
        Assert.Null(await repository.AppendReplyAsync(misplaced, messageId, 2, [], 0, Ct));
        Assert.DoesNotContain(await repository.ReadMessagesAsync(profile, conversation, Ct),
            message => message.Speaker == JournalSpeaker.Assistant);
        Assert.Empty(await repository.ReadMessagesAsync(profile, otherConversation, Ct));

        Assert.NotNull(await repository.AppendReplyAsync(Reply("Current answer"), messageId, 2, [], 0, Ct));
    }

    private JournalMessage Reply(string text) =>
        new(profile, Guid.NewGuid(), conversation, Guid.NewGuid(), JournalSpeaker.Assistant, text, Now);
}
