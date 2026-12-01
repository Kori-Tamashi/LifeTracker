using LifeTracker.Application.Abstractions;
using LifeTracker.State.Application;
using LifeTracker.State.Contracts;
using LifeTracker.State.Domain;
using Xunit;

namespace LifeTracker.State.Application.Tests;

public sealed class HistoryScenarios
{
    private static readonly Guid Profile = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-01-15T12:00:00Z");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private sealed class Clock : IUtcClock { public DateTimeOffset UtcNow => Now; }
    private sealed class Ports : IStateHistoryReader, IHistoryCursorCodec
    {
        public HistorySnapshot Snapshot { get; set; } = new(42, []);
        public HistoryCursor? Cursor { get; set; }
        public long? RequestedWatermark { get; private set; }
        public Task<HistorySnapshot> ReadSnapshotAsync(Guid profileId, long? watermark, CancellationToken ct)
        { ct.ThrowIfCancellationRequested(); RequestedWatermark = watermark; return Task.FromResult(Snapshot); }
        public string Encode(HistoryCursor cursor) { Cursor = cursor; return "snapshot-cursor"; }
        public HistoryCursor Decode(string cursor) => Cursor!;
    }
    private static AssessmentRevision Entry(int id, DateTimeOffset? at = null, AssessmentSource source = AssessmentSource.SelfReport) =>
        new(Profile, Guid.Parse($"00000000-0000-0000-0000-{id:D12}"), 1, StateMetric.Energy, new(8), at ?? Now, Now, source);

    [Fact]
    public async Task PaginationUsesStableTieBreakWatermarkAndOriginalExpiry()
    {
        var ports = new Ports { Snapshot = new(42, [Entry(3), Entry(1), Entry(2)]) };
        var query = new AssessmentHistoryQuery(ports, ports, new Clock());
        var first = await query.ExecuteAsync(Profile, null, null, 1, cancellationToken: Ct);
        Assert.Equal(Entry(1).AssessmentId, Assert.Single(first.Items).Id);
        var original = ports.Cursor!;
        var second = await query.ExecuteAsync(Profile, null, null, 1, first.NextCursor, Ct);
        Assert.Equal(Entry(2).AssessmentId, Assert.Single(second.Items).Id);
        Assert.Equal(42, ports.RequestedWatermark);
        Assert.Equal(original.ExpiresUnixSeconds, ports.Cursor!.ExpiresUnixSeconds);
        var third = await query.ExecuteAsync(Profile, null, null, 1, second.NextCursor, Ct);
        Assert.Equal(Entry(3).AssessmentId, Assert.Single(third.Items).Id);
        Assert.Null(third.NextCursor);
    }

    [Fact]
    public async Task TimeRangeIsHalfOpenAndHistoryPreservesSourceKind()
    {
        var ports = new Ports { Snapshot = new(7, [Entry(1, Now.AddHours(-1)), Entry(2, Now, AssessmentSource.AiEstimate), Entry(3, Now.AddHours(1))]) };
        var page = await new AssessmentHistoryQuery(ports, ports, new Clock()).ExecuteAsync(Profile, Now, Now.AddHours(1), cancellationToken: Ct);
        Assert.Equal("ai_estimate", Assert.Single(page.Items).SourceKind);
        ports.Snapshot = new(7, []);
        var empty = await new AssessmentHistoryQuery(ports, ports, new Clock()).ExecuteAsync(Profile, null, null, cancellationToken: Ct);
        Assert.Empty(empty.Items);
        Assert.Null(empty.NextCursor);
    }

    [Fact]
    public async Task ExpiredAndDifferentQueryCursorsCannotReadAnotherSnapshot()
    {
        var ports = new Ports { Snapshot = new(42, [Entry(1), Entry(2)]) };
        var query = new AssessmentHistoryQuery(ports, ports, new Clock());
        var first = await query.ExecuteAsync(Profile, null, null, 1, cancellationToken: Ct);
        var original = ports.Cursor!;
        ports.Cursor = original with { ExpiresUnixSeconds = Now.ToUnixTimeSeconds() };
        await Assert.ThrowsAsync<InvalidHistoryCursorException>(() => query.ExecuteAsync(Profile, null, null, 1, first.NextCursor, Ct));
        ports.Cursor = original;
        await Assert.ThrowsAsync<InvalidHistoryCursorException>(() => query.ExecuteAsync(Profile, null, null, 2, first.NextCursor, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => query.ExecuteAsync(Profile, Now, Now, cancellationToken: Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => query.ExecuteAsync(Profile, null, null, 0, cancellationToken: Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => query.ExecuteAsync(Guid.Empty, null, null, cancellationToken: Ct));
    }
}
