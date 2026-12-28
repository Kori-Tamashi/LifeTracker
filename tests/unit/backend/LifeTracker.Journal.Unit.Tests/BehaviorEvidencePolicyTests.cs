using LifeTracker.Journal.Domain;
using LifeTracker.Testing;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed class BehaviorEvidencePolicyTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);

    private static BehaviorEvidence Row(DateOnly? day, Guid? episode = null, bool resolved = true,
        BehaviorEvidenceRelation relation = BehaviorEvidenceRelation.Supports,
        ExtractionKind kind = ExtractionKind.Event, ClaimSubject subject = ClaimSubject.Owner,
        ClaimPolarity polarity = ClaimPolarity.Affirmed,
        ClaimModality modality = ClaimModality.ReportedOccurrence, bool accepted = true)
    {
        var claim = new ExtractionCandidate(Guid.NewGuid(), kind, "Синтетическое событие", subject,
            polarity, JournalSamples.Candidate().Evidence, modality, episodeId: resolved ? episode ?? Guid.NewGuid() : null);
        return new(JournalSamples.Proposal(accepted, claim), claim.Id, day, relation);
    }

    private static BehaviorEvidence[] Rows(int count, int days) => Enumerable.Range(0, count)
        .Select(index => Row(Today.AddDays(-(index % days)))).ToArray();

    [Theory]
    [InlineData(0, 1, BehaviorEvidenceStatus.InsufficientEvidence, EvidenceConfidence.Low)]
    [InlineData(1, 1, BehaviorEvidenceStatus.InsufficientEvidence, EvidenceConfidence.Low)]
    [InlineData(2, 2, BehaviorEvidenceStatus.InsufficientEvidence, EvidenceConfidence.Low)]
    [InlineData(3, 1, BehaviorEvidenceStatus.InsufficientEvidence, EvidenceConfidence.Low)]
    [InlineData(3, 2, BehaviorEvidenceStatus.Supported, EvidenceConfidence.Medium)]
    [InlineData(4, 3, BehaviorEvidenceStatus.Supported, EvidenceConfidence.Medium)]
    [InlineData(5, 2, BehaviorEvidenceStatus.Supported, EvidenceConfidence.Medium)]
    [InlineData(5, 3, BehaviorEvidenceStatus.Supported, EvidenceConfidence.High)]
    public void Br04ThresholdsUseIndependentOccurrencesAndCalendarDays(int count, int days,
        BehaviorEvidenceStatus status, EvidenceConfidence confidence)
    {
        var result = BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile, Rows(count, days), Today);
        Assert.Equal(status, result.Status);
        Assert.Equal(confidence, result.Confidence);
        Assert.Equal(count, result.IndependentEpisodes);
        Assert.Equal(Math.Min(count, days), result.CalendarDays);
    }

    [Fact]
    public void RepeatedQuotesAndClaimsForOneEpisodeDoNotIncreaseItsWeight()
    {
        var first = Row(Today);
        var second = Row(Today, first.Extraction.Candidates[0].EpisodeId);
        var result = BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile, [first, first, second], Today);
        Assert.Equal(1, result.IndependentEpisodes);
        Assert.Equal(2, result.Sources.Count);
        Assert.Equal(BehaviorEvidenceStatus.InsufficientEvidence, result.Status);
    }

    [Fact]
    public void MissingIdentityUnknownDateAndFutureOccurrenceCannotEstablishRecurrence()
    {
        var result = BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile,
            [Row(Today, resolved: false), Row(null), Row(Today.AddDays(1))], Today);
        Assert.Equal(0, result.IndependentEpisodes);
        Assert.Equal(0, result.CalendarDays);
        Assert.Equal(2, result.Excluded.Count(item => item.Reason == BehaviorEvidenceExclusion.UnknownEpisodeOrDate));
        Assert.Single(result.Excluded, item => item.Reason == BehaviorEvidenceExclusion.FutureDate);
    }

    [Fact]
    public void OneEpisodeWithConflictingDatesIsUnresolvedRatherThanSeveralDays()
    {
        var episode = Guid.NewGuid();
        var result = BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile,
            [Row(Today, episode), Row(Today.AddDays(-1), episode)], Today);
        Assert.Equal(0, result.IndependentEpisodes);
        Assert.All(result.Excluded, item => Assert.Equal(BehaviorEvidenceExclusion.ConflictingEpisodeDate, item.Reason));
    }

    [Theory]
    [InlineData(ExtractionKind.Hypothesis, ClaimSubject.Owner, ClaimPolarity.Affirmed, ClaimModality.ReportedOccurrence)]
    [InlineData(ExtractionKind.Event, ClaimSubject.OtherPerson, ClaimPolarity.Affirmed, ClaimModality.ReportedOccurrence)]
    [InlineData(ExtractionKind.Event, ClaimSubject.Owner, ClaimPolarity.Uncertain, ClaimModality.ReportedOccurrence)]
    [InlineData(ExtractionKind.Event, ClaimSubject.Owner, ClaimPolarity.Affirmed, ClaimModality.Unspecified)]
    [InlineData(ExtractionKind.Event, ClaimSubject.Owner, ClaimPolarity.Affirmed, ClaimModality.Intention)]
    [InlineData(ExtractionKind.Event, ClaimSubject.Owner, ClaimPolarity.Affirmed, ClaimModality.Hypothetical)]
    [InlineData(ExtractionKind.Event, ClaimSubject.Owner, ClaimPolarity.Affirmed, ClaimModality.Question)]
    [InlineData(ExtractionKind.Event, ClaimSubject.Owner, ClaimPolarity.Affirmed, ClaimModality.Fiction)]
    public void AcceptanceDoesNotQualifyWrongSubjectHypothesesOrNonOccurrences(ExtractionKind kind,
        ClaimSubject subject, ClaimPolarity polarity, ClaimModality modality)
    {
        var result = BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile,
            [Row(Today, kind: kind, subject: subject, polarity: polarity, modality: modality)], Today);
        Assert.Empty(result.Sources);
        Assert.Single(result.Excluded, item => item.Reason == BehaviorEvidenceExclusion.IneligibleClaim);
    }

    [Fact]
    public void NegatedOccurrencesCanSupportAnExplicitlyChosenPatternOfOmissions()
    {
        var result = BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile,
            [Row(Today, polarity: ClaimPolarity.Negated), Row(Today), Row(Today.AddDays(-1))], Today);
        Assert.Equal(BehaviorEvidenceStatus.Supported, result.Status);
    }

    [Fact]
    public void PendingRejectedAndCorrectedSourcesAreExcludedAndCorrectionRecomputesTheResult()
    {
        var rows = Rows(3, 2);
        Assert.Equal(BehaviorEvidenceStatus.Supported, BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile, rows, Today).Status);
        var first = rows[0];
        var stale = first.Extraction.SourceRevised(first.Extraction.Candidates[0].Evidence.MessageId, 2, JournalSamples.Now);
        rows[0] = first with { Extraction = stale };
        var pending = Row(Today, accepted: false);
        var rejectedSource = Row(Today, accepted: false);
        var rejected = rejectedSource with { Extraction = rejectedSource.Extraction.Decide(1, ExtractionDecision.Reject, JournalSamples.Now) };
        var result = BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile, [.. rows, pending, rejected], Today);
        Assert.Equal(BehaviorEvidenceStatus.InsufficientEvidence, result.Status);
        Assert.Equal(2, result.IndependentEpisodes);
        Assert.Equal(3, result.Excluded.Count);
        Assert.True(first.Extraction.EligibleForMemory);
    }

    [Fact]
    public void CounterexamplePreventsHighConfidenceEvenWhenItsEpisodeIsUnresolved()
    {
        var counterexample = Row(null, resolved: false, relation: BehaviorEvidenceRelation.Contradicts);
        var result = BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile, [.. Rows(5, 3), counterexample], Today);
        Assert.Equal(BehaviorEvidenceStatus.Disputed, result.Status);
        Assert.Equal(EvidenceConfidence.Low, result.Confidence);
        Assert.True(result.HasContradictions);
        Assert.Single(result.ContradictingSources);
        Assert.Equal(counterexample.Extraction.Id, result.ContradictingSources[0].ExtractionId);
    }

    [Fact]
    public void SameEpisodeCannotCountAsBothSupportingAndContradicting()
    {
        var episode = Guid.NewGuid();
        var result = BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile,
            [Row(Today, episode), Row(null, episode, relation: BehaviorEvidenceRelation.Contradicts)], Today);
        Assert.Equal(0, result.IndependentEpisodes);
        Assert.Equal(BehaviorEvidenceStatus.Disputed, result.Status);
        Assert.Contains(result.Excluded, item => item.Reason == BehaviorEvidenceExclusion.ContradictedEpisode);
    }

    [Fact]
    public void IneligibleOrFutureCounterexamplesDoNotDisputeCurrentEvidence()
    {
        var result = BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile,
            [.. Rows(5, 3), Row(Today.AddDays(1), relation: BehaviorEvidenceRelation.Contradicts),
                Row(Today, relation: BehaviorEvidenceRelation.Contradicts, accepted: false)], Today);
        Assert.Equal(EvidenceConfidence.High, result.Confidence);
        Assert.False(result.HasContradictions);
        Assert.Empty(result.ContradictingSources);
    }

    [Fact]
    public void SourceOrderingDoesNotChangeTheAssessment()
    {
        var rows = Rows(5, 3);
        var first = BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile, rows, Today);
        var second = BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile, rows.Reverse(), Today);
        Assert.Equal(first.Status, second.Status);
        Assert.Equal(first.Confidence, second.Confidence);
        Assert.Equal(first.Sources, second.Sources);
    }

    [Fact]
    public void ConflictingAnnotationsAndMixedHistoricalRevisionsRequireResolution()
    {
        var row = Row(Today);
        Assert.Throws<ArgumentException>(() => BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile,
            [row, row with { OccurredOn = Today.AddDays(-1) }], Today));
        var stale = row.Extraction.SourceRevised(row.Extraction.Candidates[0].Evidence.MessageId, 2, JournalSamples.Now);
        Assert.Throws<ArgumentException>(() => BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile,
            [row, row with { Extraction = stale }], Today));
    }

    [Fact]
    public void ScopeAndCandidateIdentityAreValidated()
    {
        var row = Row(Today);
        Assert.Throws<ArgumentException>(() => BehaviorEvidencePolicy.Evaluate(Guid.NewGuid(), [row], Today));
        Assert.Throws<ArgumentException>(() => BehaviorEvidencePolicy.Evaluate(Guid.Empty, [row], Today));
        Assert.Throws<ArgumentException>(() => BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile,
            [row with { CandidateId = Guid.NewGuid() }], Today));
        Assert.Throws<ArgumentException>(() => BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile,
            [row with { Relation = (BehaviorEvidenceRelation)99 }], Today));
        Assert.Throws<ArgumentNullException>(() => BehaviorEvidencePolicy.Evaluate(JournalSamples.Profile, null!, Today));
    }
}
