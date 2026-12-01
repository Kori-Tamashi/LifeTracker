using LifeTracker.Journal.Domain;

namespace LifeTracker.Testing;

/// <summary>Object mother for stable synthetic journal states.</summary>
public static class JournalSamples
{
    public static readonly Guid Profile = Guid.NewGuid();
    public static readonly Guid ConversationId = Guid.NewGuid();
    public static readonly Guid Message = Guid.NewGuid();
    public static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-24T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
    public static ExtractionCandidate Candidate(ExtractionKind kind = ExtractionKind.Event,
        Guid? profile = null, Guid? conversation = null, ClaimSubject subject = ClaimSubject.Owner,
        ClaimPolarity polarity = ClaimPolarity.Negated) => new ExtractionCandidateBuilder
        {
            Kind = kind,
            ProfileId = profile ?? Profile,
            ConversationId = conversation ?? ConversationId,
            Subject = subject,
            Polarity = polarity
        }.Build();
    public static ExtractionRevision Proposal(bool auto = false, params ExtractionCandidate[] candidates) =>
        ExtractionRevision.Propose(Profile, Guid.NewGuid(), ConversationId, Guid.NewGuid(), "synthetic-model-v1",
            candidates.Length == 0 ? [Candidate()] : candidates, Now, auto);

}
