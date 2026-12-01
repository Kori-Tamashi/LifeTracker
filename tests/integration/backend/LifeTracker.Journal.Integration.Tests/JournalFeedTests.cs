using LifeTracker.Application.Abstractions;
using LifeTracker.Journal.Application;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;
using LifeTracker.Journal.Infrastructure;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests
{
    private static readonly byte[] FeedKey = Enumerable.Repeat((byte)19, 32).ToArray();
    private sealed class FeedClock : IUtcClock { public DateTimeOffset UtcNow { get; set; } = Now; }
    private JournalMessageFeedQuery Feed(IUtcClock? clock = null) => new(repository, new HmacJournalFeedCursorCodec(FeedKey), clock ?? new Clock());

    [Fact]
    public async Task FeedSnapshotExcludesLaterMessagesAndCorrectionsAcrossRestartAndVacuum()
    {
        for (var i = 0; i < 3; i++) { await Accept(TextCommand() with { IdempotencyKey = "synthetic-feed-key-" + i }); }
        var original = (await Feed().ExecuteAsync(profile, ct: Ct)).Items.ToArray();
        var first = await Feed().ExecuteAsync(profile, 1, ct: Ct);
        var target = original[^1];
        await Correct(new(profile, Guid.NewGuid(), "synthetic-feed-correction", target.Id, 1, "Later synthetic correction."));
        await Accept(TextCommand() with { IdempotencyKey = "synthetic-later-key" });
        await using (var vacuum = store.Connection.CreateCommand()) { vacuum.CommandText = "VACUUM;"; await vacuum.ExecuteNonQueryAsync(Ct); }
        await Restart();
        var items = first.Items.ToList();
        var cursor = first.NextCursor;
        while (cursor is not null)
        {
            var page = await Feed().ExecuteAsync(profile, 1, cursor, Ct);
            Assert.Single(page.Items);
            items.AddRange(page.Items);
            cursor = page.NextCursor;
        }
        Assert.Equal(original.Select(x => x.Id), items.Select(x => x.Id));
        Assert.All(items, item => Assert.Equal(1, item.Revision));
        Assert.Equal(target.Text, items.Single(x => x.Id == target.Id).Text);
        var fresh = await Feed().ExecuteAsync(profile, ct: Ct);
        Assert.Equal(5, fresh.Items.Count);
        Assert.Equal(2, fresh.Items.Single(x => x.Id == target.Id).Revision);
    }

    [Fact]
    public async Task FeedRejectsChangedLimitProfileTamperingAndExpiry()
    {
        await Accept(TextCommand());
        var clock = new FeedClock();
        var first = await Feed(clock).ExecuteAsync(profile, 1, ct: Ct);
        var cursor = Assert.IsType<string>(first.NextCursor);
        await Assert.ThrowsAsync<InvalidJournalCursorException>(() => Feed(clock).ExecuteAsync(profile, 2, cursor, Ct));
        await Assert.ThrowsAsync<InvalidJournalCursorException>(() => Feed(clock).ExecuteAsync(Guid.NewGuid(), 1, cursor, Ct));
        await Assert.ThrowsAsync<InvalidJournalCursorException>(() => Feed(clock).ExecuteAsync(profile, 1, cursor + "0", Ct));
        clock.UtcNow += TimeSpan.FromHours(24);
        await Assert.ThrowsAsync<InvalidJournalCursorException>(() => Feed(clock).ExecuteAsync(profile, 1, cursor, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => Feed().ExecuteAsync(profile, 101, ct: Ct));
    }

    [Fact]
    public async Task FeedIsOwnerScopedBoundedAndTiesUseStableIdOrder()
    {
        for (var i = 0; i < 3; i++) { await Accept(TextCommand(conversation) with { IdempotencyKey = "synthetic-tie-key-" + i }); }
        await repository.AppendMessageAsync(new(profile, Guid.NewGuid(), conversation, Guid.NewGuid(), JournalSpeaker.Assistant, "Synthetic assistant", Now), Ct);
        var page = await Feed().ExecuteAsync(profile, ct: Ct);
        Assert.Equal(4, page.Items.Count);
        Assert.All(page.Items, item => Assert.Equal("owner", item.Role));
        Assert.Equal(page.Items.Select(x => x.Id.ToString("D")).Order(StringComparer.Ordinal), page.Items.Select(x => x.Id.ToString("D")));
        Assert.Equal(2, (await repository.ReadFeedAsync(profile, null, null, null, 2, Ct)).Items.Count);
        Assert.Empty((await Feed().ExecuteAsync(Guid.NewGuid(), ct: Ct)).Items);
    }

    [Fact]
    public async Task LegacyMessageIndexPreparationIsIdempotentAndDoesNotRewriteSnapshots()
    {
        await Correct(Correction());
        await using (var remove = store.Connection.CreateCommand())
        {
            remove.CommandText = "DELETE FROM state_commits WHERE profile_id=$p AND entity_id=$id;";
            remove.Parameters.AddWithValue("$p", profile.ToString("D"));
            remove.Parameters.AddWithValue("$id", messageId.ToString("D"));
            await remove.ExecuteNonQueryAsync(Ct);
        }
        await repository.PrepareMessageFeedAsync(profile, Ct);
        var first = Assert.Single((await Feed().ExecuteAsync(profile, ct: Ct)).Items);
        Assert.Equal(2, first.Revision);
        await repository.PrepareMessageFeedAsync(profile, Ct);
        Assert.Equal(first, Assert.Single((await Feed().ExecuteAsync(profile, ct: Ct)).Items));
        Assert.Equal(OwnerText, (await repository.ReadMessageHistoryAsync(profile, messageId, Ct))[0].Text);
        await using var count = store.Connection.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM state_commits WHERE profile_id=$p AND entity_id=$id;";
        count.Parameters.AddWithValue("$p", profile.ToString("D"));
        count.Parameters.AddWithValue("$id", messageId.ToString("D"));
        Assert.Equal(2L, await count.ExecuteScalarAsync(Ct));
    }
}
