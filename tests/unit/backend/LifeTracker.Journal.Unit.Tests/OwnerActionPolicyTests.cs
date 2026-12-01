using LifeTracker.Journal.Domain;
using LifeTracker.Testing;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed class OwnerActionPolicyTests
{
    private static ExtractionCandidate Claim(ClaimModality modality = ClaimModality.ReportedOccurrence,
        ExtractionKind kind = ExtractionKind.Event, ClaimSubject subject = ClaimSubject.Owner,
        ClaimPolarity polarity = ClaimPolarity.Affirmed) => new(Guid.NewGuid(), kind, "Synthetic action",
        subject, polarity, JournalSamples.Candidate().Evidence, modality);

    [Theory]
    [InlineData(ClaimModality.ReportedOccurrence, OwnerActionDisposition.MaySupportReportedAction)]
    [InlineData(ClaimModality.Unspecified, OwnerActionDisposition.UnknownModality)]
    [InlineData(ClaimModality.Intention, OwnerActionDisposition.NotAnOccurrence)]
    [InlineData(ClaimModality.Hypothetical, OwnerActionDisposition.NotAnOccurrence)]
    [InlineData(ClaimModality.Question, OwnerActionDisposition.NotAnOccurrence)]
    [InlineData(ClaimModality.Fiction, OwnerActionDisposition.NotAnOccurrence)]
    public void AutoConfirmationDoesNotTurnIntentionsOrUnknownLegacyClaimsIntoActions(
        ClaimModality modality, OwnerActionDisposition expected)
    {
        var claim = Claim(modality);
        var extraction = JournalSamples.Proposal(true, claim);
        Assert.True(extraction.EligibleForMemory);
        Assert.Equal(expected, OwnerActionPolicy.Evaluate(extraction, claim.Id));
        Assert.Equal(modality, extraction.Candidates[0].Modality);
    }

    [Fact]
    public void ReviewAndSourceCorrectionControlActionEligibilityWithoutErasingHistory()
    {
        var claim = Claim();
        var pending = JournalSamples.Proposal(false, claim);
        Assert.Equal(OwnerActionDisposition.NotAccepted, OwnerActionPolicy.Evaluate(pending, claim.Id));
        var accepted = pending.Decide(1, ExtractionDecision.Confirm, JournalSamples.Now);
        Assert.Equal(OwnerActionDisposition.MaySupportReportedAction, OwnerActionPolicy.Evaluate(accepted, claim.Id));
        var stale = accepted.SourceRevised(claim.Evidence.MessageId, 2, JournalSamples.Now);
        Assert.Equal(OwnerActionDisposition.StaleSource, OwnerActionPolicy.Evaluate(stale, claim.Id));
        var rejected = pending.Decide(1, ExtractionDecision.Reject, JournalSamples.Now);
        Assert.Equal(OwnerActionDisposition.NotAccepted, OwnerActionPolicy.Evaluate(rejected, claim.Id));
        Assert.Throws<KeyNotFoundException>(() => OwnerActionPolicy.Evaluate(accepted, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(ExtractionKind.Hypothesis, ClaimSubject.Owner, ClaimPolarity.Affirmed, OwnerActionDisposition.NotAnEvent)]
    [InlineData(ExtractionKind.PersonMention, ClaimSubject.Owner, ClaimPolarity.Affirmed, OwnerActionDisposition.NotAnEvent)]
    [InlineData(ExtractionKind.Event, ClaimSubject.OtherPerson, ClaimPolarity.Affirmed, OwnerActionDisposition.OtherPerson)]
    [InlineData(ExtractionKind.Event, ClaimSubject.Owner, ClaimPolarity.Negated, OwnerActionDisposition.NotAffirmed)]
    [InlineData(ExtractionKind.Event, ClaimSubject.Owner, ClaimPolarity.Uncertain, OwnerActionDisposition.NotAffirmed)]
    public void ClassificationIsNotPromotedByAcceptance(ExtractionKind kind, ClaimSubject subject,
        ClaimPolarity polarity, OwnerActionDisposition expected)
    {
        var claim = Claim(kind: kind, subject: subject, polarity: polarity);
        Assert.Equal(expected, OwnerActionPolicy.Evaluate(JournalSamples.Proposal(true, claim), claim.Id));
    }

    [Fact]
    public void UnknownModalityEnumIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Claim((ClaimModality)99));
    }
}
