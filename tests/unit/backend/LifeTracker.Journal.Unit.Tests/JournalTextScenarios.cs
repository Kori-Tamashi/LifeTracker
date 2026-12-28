using LifeTracker.Application.Abstractions;
using LifeTracker.Journal.Application;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;
using LifeTracker.Testing;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed class JournalTextScenarios
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Guid Profile = JournalSamples.Profile;
    private static readonly Guid MessageId = JournalSamples.Message;
    private static readonly DateTimeOffset Now = JournalSamples.Now;
    private sealed class Clock : IUtcClock { public DateTimeOffset UtcNow => Now.ToOffset(TimeSpan.FromHours(3)); }

    // Passive port double: supplies results and records interactions; contains no persistence rules.
    private sealed class Ports : IJournalTextRepository, IJournalMessageCorrectionRepository, IJournalMessageHistoryReader,
        IJournalFeedReader, IJournalFeedCursorCodec, IJournalReplyRepository, IJournalReplyGenerator
    {
        public JournalTextReceipt? Receipt { get; set; }
        public JournalTextCommit? Commit { get; private set; }
        public JournalMessage? Message { get; set; }
        public string? SearchQuery { get; private set; }
        public JournalReplyRequest? ReplyRequest { get; private set; }
        public (Guid Message, int Revision)? ReplySource { get; private set; }
        public JournalMessage? SavedReply { get; set; }

        public Task<long> ReadMemoryEpochAsync(Guid profileId, CancellationToken ct = default) => Task.FromResult(0L);

        public Task<JournalMessage?> FindCurrentReplyAsync(
            Guid profileId, Guid ownerMessageId, int ownerRevision, CancellationToken ct = default) =>
            Task.FromResult(SavedReply);

        public bool RejectReply { get; set; }

        public Task<IReadOnlyList<JournalSearchHit>> SearchMemoryAsync(
            Guid profileId, string query, Guid? personId = null, CancellationToken ct = default)
        {
            SearchQuery = query;
            return Task.FromResult<IReadOnlyList<JournalSearchHit>>([]);
        }

        public Task<string> GenerateAsync(JournalReplyRequest request, CancellationToken ct)
        {
            ReplyRequest = request;
            return Task.FromResult("Synthetic answer");
        }

        public Task<JournalMessage?> AppendReplyAsync(
            JournalMessage reply, Guid ownerMessageId, int ownerRevision, IReadOnlyList<JournalSearchHit> memory, long expectedMemoryEpoch, CancellationToken ct = default)
        {
            ReplySource = (ownerMessageId, ownerRevision);
            return Task.FromResult(RejectReply ? null : reply);
        }
        public CorrectJournalMessageCommand? Correction { get; private set; }
        public Exception? CorrectionError { get; set; }
        public int Calls { get; private set; }
        public IReadOnlyList<JournalHistoryItem> History { get; set; } = [];
        public JournalFeedSlice Feed { get; set; } = new(12, []);
        public JournalFeedCursor? Cursor { get; set; }
        public (Guid Profile, int? Before, int Take)? HistoryRequest { get; private set; }
        public (long? Watermark, long? Last, Guid? Id, int Take)? FeedRequest { get; private set; }
        public Task<JournalTextReceipt?> FindTextReceiptAsync(Guid profileId, string key, string fingerprint, CancellationToken ct)
        { Calls++; return Task.FromResult(Receipt); }
        public Task<JournalTextReceipt> AcceptTextAsync(JournalTextCommit commit, CancellationToken ct)
        { Commit = commit; return Task.FromResult(new JournalTextReceipt(commit.Command.CommandId, commit.Message.Id, commit.Message.ConversationId, 1, commit.Message.RecordedAt)); }
        public Task<JournalMessage?> FindMessageAsync(Guid profileId, Guid messageId, CancellationToken ct) => Task.FromResult(Message);
        public Task<MessageCorrectionReceipt> CorrectMessageAsync(CorrectJournalMessageCommand command, DateTimeOffset at, CancellationToken ct)
        {
            Correction = command;
            return CorrectionError is null ? Task.FromResult(new MessageCorrectionReceipt(command.CommandId, command.MessageId, 2, []))
                : Task.FromException<MessageCorrectionReceipt>(CorrectionError);
        }
        public Task<IReadOnlyList<JournalHistoryItem>> ReadHistoryPageAsync(Guid profileId, Guid messageId, int? beforeRevision, int take, CancellationToken ct)
        { HistoryRequest = (profileId, beforeRevision, take); return Task.FromResult(History); }
        public Task<JournalFeedSlice> ReadFeedAsync(Guid profileId, long? watermark, long? lastMilliseconds, Guid? lastId, int take, CancellationToken ct)
        { FeedRequest = (watermark, lastMilliseconds, lastId, take); return Task.FromResult(Feed); }
        public string Encode(JournalFeedCursor value) { Cursor = value; return "opaque-cursor"; }
        public JournalFeedCursor Decode(string value) => Cursor!;
    }

    private static AcceptJournalTextCommand Command() => new(Profile, Guid.NewGuid(), "synthetic-text-key", null, "Synthetic owner note");
    private static JournalMessage Message(int revision = 1, Guid? profile = null, JournalSpeaker speaker = JournalSpeaker.Owner, Guid? id = null) =>
        JournalMessage.Rehydrate(profile ?? Profile, id ?? MessageId, JournalSamples.ConversationId, Guid.NewGuid(), speaker, "Revision " + revision, Now, revision);

    [Fact]
    public async Task SavedReplySkipsMemorySearchAndGeneration()
    {
        var savedReply = Message(speaker: JournalSpeaker.Assistant, id: Guid.NewGuid());
        var ports = new Ports { Message = Message(), SavedReply = savedReply };
        var handler = new GenerateJournalReplyHandler(ports, ports, ports, new Clock());

        Assert.Equal(savedReply, await handler.ExecuteAsync(Profile, MessageId, 1, Ct));
        Assert.Null(ports.SearchQuery);
        Assert.Null(ports.ReplyRequest);
        Assert.Null(ports.ReplySource);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplyUsesBoundedSearchAndHonorsTheStorageFence(bool whitespacePrefix)
    {
        var ownerText = whitespacePrefix ? new string(' ', 1000) + "hi" : new string('x', 999) + "😀";
        var ports = new Ports
        {
            Message = JournalMessage.Rehydrate(Profile, MessageId, JournalSamples.ConversationId, Guid.NewGuid(),
                JournalSpeaker.Owner, ownerText, Now, 2),
            RejectReply = whitespacePrefix,
        };
        var handler = new GenerateJournalReplyHandler(ports, ports, ports, new Clock());

        var reply = await handler.GenerateAsync(Profile, MessageId, 2, Ct);

        Assert.Equal(whitespacePrefix ? null : new string('x', 999), ports.SearchQuery);
        Assert.Equal(ownerText, ports.ReplyRequest?.OwnerText);
        Assert.Equal((MessageId, 2), ports.ReplySource);
        Assert.Equal(whitespacePrefix ? null : "Synthetic answer", reply?.Text);
        Assert.Equal(whitespacePrefix ? null : "assistant", reply?.Role);
    }

    [Fact]
    public async Task InvalidOrStaleSourceNeverCallsTheGenerator()
    {
        var ports = new Ports { Message = Message(revision: 2) };
        var handler = new GenerateJournalReplyHandler(ports, ports, ports, new Clock());

        await Assert.ThrowsAsync<ArgumentException>(() => handler.GenerateAsync(Profile, MessageId, 0, Ct));
        Assert.Null(await handler.GenerateAsync(Profile, MessageId, 1, Ct));
        Assert.Null(ports.SearchQuery);
        Assert.Null(ports.ReplyRequest);
        Assert.Null(ports.ReplySource);
    }

    [Fact]
    public async Task AcceptanceCreatesOwnerSourceAndOnlyCreatesConversationWhenNeeded()
    {
        var ports = new Ports();
        var handler = new AcceptJournalTextHandler(ports, new Clock());
        var command = Command();
        var receipt = await handler.ExecuteAsync(command, Ct);
        Assert.NotNull(ports.Commit!.NewConversation);
        Assert.Equal(JournalSpeaker.Owner, ports.Commit.Message.Speaker);
        Assert.Equal(command.Text, ports.Commit.Message.Text);
        Assert.Equal(Now, ports.Commit.Message.RecordedAt);
        Assert.Equal(TimeSpan.Zero, ports.Commit.Message.RecordedAt.Offset);
        Assert.Equal(receipt.ConversationId, ports.Commit.NewConversation.Id);
        await handler.ExecuteAsync(command with { ConversationId = JournalSamples.ConversationId }, Ct);
        Assert.Null(ports.Commit.NewConversation);
        Assert.Equal(JournalSamples.ConversationId, ports.Commit.Message.ConversationId);
    }

    [Fact]
    public async Task ReplayReturnsOriginalReceiptWithoutNewSourceAndFingerprintIgnoresDeliveryIdentity()
    {
        var command = Command();
        var ports = new Ports { Receipt = new(command.CommandId, MessageId, JournalSamples.ConversationId, 1, Now) };
        var receipt = await new AcceptJournalTextHandler(ports, new Clock()).ExecuteAsync(command, Ct);
        Assert.Same(ports.Receipt, receipt);
        Assert.Null(ports.Commit);
        Assert.Equal(JournalTextValidation.Fingerprint(command), JournalTextValidation.Fingerprint(command with { CommandId = Guid.NewGuid(), IdempotencyKey = "another-valid-key" }));
        Assert.NotEqual(JournalTextValidation.Fingerprint(command), JournalTextValidation.Fingerprint(command with { Text = "Different source" }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task InvalidAcceptanceNeverReachesRepository(int invalid)
    {
        var ports = new Ports();
        var input = Command();
        input = invalid switch
        {
            0 => input with { ProfileId = Guid.Empty },
            1 => input with { CommandId = Guid.Empty },
            2 => input with { ConversationId = Guid.Empty },
            3 => input with { IdempotencyKey = "bad\nkey!" },
            _ => input with { Text = " " }
        };
        await Assert.ThrowsAnyAsync<ArgumentException>(() => new AcceptJournalTextHandler(ports, new Clock()).ExecuteAsync(input, Ct));
        Assert.Equal(0, ports.Calls);
    }

    [Fact]
    public async Task CancellationStopsAcceptanceBeforeAnyPortCall()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var ports = new Ports();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AcceptJournalTextHandler(ports, new Clock()).ExecuteAsync(Command(), cancellation.Token));
        Assert.Equal(0, ports.Calls);
    }

    [Theory]
    [InlineData(JournalSpeaker.Owner, "owner")]
    [InlineData(JournalSpeaker.Assistant, "assistant")]
    public async Task ReadPreservesMessageRevisionAndSpeaker(JournalSpeaker speaker, string expected)
    {
        var ports = new Ports { Message = Message(3, speaker: speaker) };
        var record = await new GetJournalMessageQuery(ports).ExecuteAsync(Profile, MessageId, Ct);
        Assert.Equal(3, record.Revision);
        Assert.Equal(expected, record.Role);
        Assert.Equal(ports.Message.Text, record.Text);
    }

    [Fact]
    public async Task MissingAndOutOfScopeMessagesCannotBeReturned()
    {
        var ports = new Ports();
        var query = new GetJournalMessageQuery(ports);
        await Assert.ThrowsAsync<JournalMessageNotFoundException>(() => query.ExecuteAsync(Profile, MessageId, Ct));
        ports.Message = Message(profile: Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidOperationException>(() => query.ExecuteAsync(Profile, MessageId, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => query.ExecuteAsync(Guid.Empty, MessageId, Ct));
    }

    [Fact]
    public async Task CorrectionTranslatesMissingSourceAndReturnsReceiptThroughPublicPort()
    {
        var ports = new Ports();
        ICorrectJournalText handler = new CorrectJournalMessageHandler(ports, new Clock());
        var command = new CorrectJournalTextCommand(Profile, Guid.NewGuid(), "synthetic-correction-key", MessageId, 1, "Corrected source");
        var result = await handler.ExecuteAsync(command, Ct);
        Assert.Equal(2, result.Revision);
        Assert.Equal(command.Text, ports.Correction!.Text);
        ports.CorrectionError = new KeyNotFoundException();
        await Assert.ThrowsAsync<JournalMessageNotFoundException>(() => handler.ExecuteAsync(command, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => handler.ExecuteAsync(command with { ExpectedRevision = 0 }, Ct));
        Assert.Equal(ports.Correction.Fingerprint(), (ports.Correction with { CommandId = Guid.NewGuid() }).Fingerprint());
    }

    [Fact]
    public async Task HistoryIsBoundedDescendingAndReturnsExclusiveContinuation()
    {
        var ports = new Ports { History = [new(Message(4), Now), new(Message(3), Now), new(Message(2), Now)] };
        var query = new JournalTextHistoryQuery(ports);
        var page = await query.ExecuteAsync(Profile, MessageId, 2, 5, Ct);
        Assert.Equal(new[] { 4, 3 }, page.Items.Select(v => v.Revision));
        Assert.Equal(3, page.NextBeforeRevision);
        Assert.Equal((Profile, (int?)5, 3), ports.HistoryRequest);
        ports.History = [];
        Assert.Null((await query.ExecuteAsync(Profile, MessageId, ct: Ct)).NextBeforeRevision);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task HistoryRejectsUnorderedWrongOwnerOrWrongBoundaryRows(int invalid)
    {
        var ports = new Ports
        {
            History = invalid switch
            {
                0 => [new(Message(1), Now), new(Message(2), Now)],
                1 => [new(Message(1, profile: Guid.NewGuid()), Now)],
                _ => [new(Message(3), Now)]
            }
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => new JournalTextHistoryQuery(ports).ExecuteAsync(Profile, MessageId, 2, 3, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => new JournalTextHistoryQuery(ports).ExecuteAsync(Profile, MessageId, 0, ct: Ct));
    }

    [Fact]
    public async Task FeedCarriesSnapshotAndOriginalExpiryAcrossPagesAndRejectsExpiredOrOtherQueryCursor()
    {
        var ports = new Ports { Feed = new(42, [new(Message(2), 200), new(Message(1, id: Guid.NewGuid()), 100)]) };
        var query = new JournalMessageFeedQuery(ports, ports, new Clock());
        var first = await query.ExecuteAsync(Profile, 1, ct: Ct);
        Assert.Single(first.Items);
        Assert.Equal("opaque-cursor", first.NextCursor);
        var original = ports.Cursor!;
        Assert.Equal(42, original.Watermark);
        Assert.Equal(200, original.LastMilliseconds);
        ports.Feed = new(42, []);
        Assert.Null((await query.ExecuteAsync(Profile, 1, first.NextCursor, Ct)).NextCursor);
        Assert.Equal((42L, 200L, (Guid?)MessageId, 2), ports.FeedRequest);
        ports.Cursor = original with { Expires = Now.ToUnixTimeSeconds() };
        await Assert.ThrowsAsync<InvalidJournalCursorException>(() => query.ExecuteAsync(Profile, 1, first.NextCursor, Ct));
        ports.Cursor = original;
        await Assert.ThrowsAsync<InvalidJournalCursorException>(() => query.ExecuteAsync(Guid.NewGuid(), 1, first.NextCursor, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => query.ExecuteAsync(Profile, 101, ct: Ct));
    }
}
