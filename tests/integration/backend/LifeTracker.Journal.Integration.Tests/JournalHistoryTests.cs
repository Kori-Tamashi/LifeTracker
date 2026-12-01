using LifeTracker.Journal.Application;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests
{
    [Fact]
    public async Task BoundedHistoryRetainsTextsAndContinuationExcludesLaterCorrectionsAfterRestart()
    {
        for (var revision = 2; revision <= 5; revision++)
        {
            await repository.CorrectMessageAsync(new(profile, Guid.NewGuid(), "synthetic-history-" + revision,
                messageId, revision - 1, "Synthetic version " + revision), Now.AddMinutes(revision), Ct);
        }
        var query = new JournalTextHistoryQuery(repository);
        var first = await query.ExecuteAsync(profile, messageId, 2, ct: Ct);
        Assert.Equal(new[] { 5, 4 }, first.Items.Select(v => v.Revision));
        Assert.Equal(Now.AddMinutes(5), first.Items[0].SavedAt);
        Assert.Equal(4, first.NextBeforeRevision);
        await repository.CorrectMessageAsync(new(profile, Guid.NewGuid(), "synthetic-history-6",
            messageId, 5, "Synthetic version 6"), Now.AddMinutes(6), Ct);
        await Restart();
        query = new(repository);
        var second = await query.ExecuteAsync(profile, messageId, 2, first.NextBeforeRevision, Ct);
        Assert.Equal(new[] { 3, 2 }, second.Items.Select(v => v.Revision));
        var last = await query.ExecuteAsync(profile, messageId, 2, second.NextBeforeRevision, Ct);
        Assert.Equal(OwnerText, Assert.Single(last.Items).Text);
        Assert.Null(last.NextBeforeRevision);
        Assert.Equal(6, (await query.ExecuteAsync(profile, messageId, ct: Ct)).Items[0].Revision);
        Assert.Empty((await query.ExecuteAsync(profile, messageId, beforeRevision: 1, ct: Ct)).Items);
        Assert.Equal(Now, (await repository.FindMessageAsync(profile, messageId, Ct))!.RecordedAt);
    }

    [Fact]
    public async Task HistoryIsRestrictedToAnExistingOwnerMessageOfTheProfile()
    {
        var query = new JournalTextHistoryQuery(repository);
        await Assert.ThrowsAsync<JournalMessageNotFoundException>(() => query.ExecuteAsync(Guid.NewGuid(), messageId, ct: Ct));
        await Assert.ThrowsAsync<JournalMessageNotFoundException>(() => query.ExecuteAsync(profile, Guid.NewGuid(), ct: Ct));
        var assistant = Guid.NewGuid();
        await repository.AppendMessageAsync(new(profile, assistant, conversation, Guid.NewGuid(), JournalSpeaker.Assistant, "Synthetic reply", Now), Ct);
        await Assert.ThrowsAsync<JournalMessageNotFoundException>(() => query.ExecuteAsync(profile, assistant, ct: Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => query.ExecuteAsync(profile, messageId, 0, ct: Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => query.ExecuteAsync(profile, messageId, 101, ct: Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => query.ExecuteAsync(profile, messageId, beforeRevision: 0, ct: Ct));
    }
}
