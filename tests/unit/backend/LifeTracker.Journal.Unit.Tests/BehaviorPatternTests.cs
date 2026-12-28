using LifeTracker.Journal.Domain;
using LifeTracker.Testing;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed class BehaviorPatternTests
{
    private static readonly DateOnly Day = new(2026, 12, 27);
    private static BehaviorPatternBinding Binding(Guid? episode = null, DateOnly? day = null) => new(Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), 1, episode ?? Guid.NewGuid(), day ?? Day, BehaviorEvidenceRelation.Supports);
    private static BehaviorPattern Pattern(params BehaviorPatternBinding[] rows) => new(JournalSamples.Profile,
        Guid.NewGuid(), "  Синтетическое наблюдение  ", 1, rows);

    [Fact]
    public void UpdatingAnObservationPreservesItsPriorSnapshotAndSourceIdentity()
    {
        var first = Binding();
        var original = Pattern(first);
        var revised = new BehaviorPatternBinding(first.ExtractionId, first.CandidateId, first.MessageId,
            2, first.EpisodeId, Day, BehaviorEvidenceRelation.Contradicts);
        var current = original.Put(revised, first.ExtractionId);
        Assert.Equal("Синтетическое наблюдение", original.Title);
        Assert.Equal(1, original.Revision);
        Assert.Equal(first, Assert.Single(original.Evidence));
        Assert.Equal(2, current.Revision);
        Assert.Equal(revised, Assert.Single(current.Evidence));
        Assert.Equal(2, original.Put(Binding(), null).Evidence.Count);
    }

    [Fact]
    public void EpisodeReuseRequiresAnExistingIdentityAndAConsistentDate()
    {
        var first = Binding();
        var pattern = Pattern(first);
        var proposed = Guid.NewGuid();
        Assert.Equal(proposed, pattern.ResolveEpisode(null, proposed, Day, null));
        Assert.Equal(first.EpisodeId, pattern.ResolveEpisode(first.EpisodeId, proposed, Day, null));
        Assert.Equal(first.EpisodeId, pattern.ResolveEpisode(first.EpisodeId, proposed, Day.AddDays(-1), first.ExtractionId));
        Assert.Throws<ArgumentException>(() => pattern.ResolveEpisode(Guid.NewGuid(), proposed, Day, null));
        Assert.Throws<ArgumentException>(() => pattern.ResolveEpisode(first.EpisodeId, proposed, Day.AddDays(-1), null));
        Assert.Throws<ArgumentException>(() => pattern.ResolveEpisode(null, first.EpisodeId, Day, null));
        Assert.Throws<ArgumentException>(() => pattern.ResolveEpisode(Guid.Empty, proposed, Day, null));
        Assert.Throws<ArgumentException>(() => pattern.ResolveEpisode(null, Guid.Empty, Day, null));
    }

    [Fact]
    public void DuplicateSourcesAndCorrectionsToAnotherIdentityAreRejected()
    {
        var first = Binding();
        var pattern = Pattern(first);
        Assert.Throws<InvalidOperationException>(() => pattern.Put(first, null));
        Assert.Throws<ArgumentException>(() => pattern.Put(Binding(), first.ExtractionId));
        Assert.Throws<ArgumentException>(() => pattern.Put(first, Guid.NewGuid()));
        Assert.Throws<ArgumentNullException>(() => pattern.Put(null!, null));
        Assert.Throws<ArgumentException>(() => Pattern(first, first));
        Assert.Throws<ArgumentException>(() => new BehaviorPattern(JournalSamples.Profile, Guid.NewGuid(), "", 1, []));
        Assert.Throws<ArgumentException>(() => new BehaviorPattern(JournalSamples.Profile, Guid.NewGuid(), new string('x', 121), 1, []));
        Assert.Throws<ArgumentException>(() => new BehaviorPattern(JournalSamples.Profile, Guid.NewGuid(), "one\ntwo", 1, []));
        Assert.Throws<ArgumentException>(() => new BehaviorPattern(JournalSamples.Profile, Guid.NewGuid(), "Synthetic", 0, []));
        Assert.Throws<ArgumentNullException>(() => new BehaviorPattern(JournalSamples.Profile, Guid.NewGuid(), "Synthetic", 1, null!));
        Assert.Throws<ArgumentException>(() => Pattern([null!]));
    }

    [Fact]
    public void ObservationCapacityIsEnforcedWithoutChangingExistingEvidence()
    {
        var rows = Enumerable.Range(0, BehaviorPattern.MaximumEvidence).Select(_ => Binding()).ToArray();
        var pattern = Pattern(rows);
        Assert.Throws<InvalidOperationException>(() => pattern.Put(Binding(), null));
        Assert.Equal(BehaviorPattern.MaximumEvidence, pattern.Evidence.Count);
        Assert.Throws<ArgumentException>(() => Pattern([.. rows, Binding()]));
        Assert.Throws<ArgumentException>(() => new BehaviorPatternBinding(Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), Day, BehaviorEvidenceRelation.Supports));
        Assert.Throws<ArgumentException>(() => new BehaviorPatternBinding(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0, Guid.NewGuid(), Day, BehaviorEvidenceRelation.Supports));
        Assert.Throws<ArgumentException>(() => new BehaviorPatternBinding(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), Day, (BehaviorEvidenceRelation)99));
    }

    [Fact]
    public void AcceptedEvidenceCanBeExplicitlyCorrectedOrReconfirmedWithItsHistoryIntact()
    {
        var pending = JournalSamples.Proposal();
        var accepted = pending.Decide(1, ExtractionDecision.Confirm, JournalSamples.Now);
        var original = Assert.Single(accepted.Candidates);
        var edited = new ExtractionCandidate(original.Id, original.Kind, "Исправленное событие", original.Subject,
            original.Polarity, original.Evidence, original.Modality);
        var revised = accepted.CorrectAcceptedEvidence(2, [edited], 1, JournalSamples.Now);
        Assert.Equal(3, revised.Revision);
        Assert.Equal(ExtractionReviewKind.Edited, revised.ReviewKind);
        Assert.Equal(original.Content, Assert.Single(accepted.Candidates).Content);
        var stale = revised.SourceRevised(original.Evidence.MessageId, 2, JournalSamples.Now);
        var reconfirmed = stale.CorrectAcceptedEvidence(4, [edited], 2, JournalSamples.Now);
        Assert.True(reconfirmed.EligibleForMemory);
        Assert.Equal(2, reconfirmed.InputMessageRevision);
        Assert.Throws<InvalidOperationException>(() => pending.CorrectAcceptedEvidence(1, [edited], 1, JournalSamples.Now));
        Assert.Throws<InvalidOperationException>(() => accepted.CorrectAcceptedEvidence(1, [edited], 1, JournalSamples.Now));
        Assert.Throws<ArgumentException>(() => accepted.CorrectAcceptedEvidence(2, [], 1, JournalSamples.Now));
        Assert.Throws<ArgumentException>(() => revised.CorrectAcceptedEvidence(3, [edited], 0, JournalSamples.Now));
        Assert.Throws<ArgumentNullException>(() => accepted.CorrectAcceptedEvidence(2, null!, 1, JournalSamples.Now));
    }
}
