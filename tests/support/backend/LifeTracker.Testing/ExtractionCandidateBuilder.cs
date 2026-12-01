using LifeTracker.Journal.Domain;

namespace LifeTracker.Testing;

/// <summary>Creates varied claims without hiding the fields relevant to a scenario.</summary>
public sealed record ExtractionCandidateBuilder
{
    public Guid ProfileId { get; init; } = JournalSamples.Profile;
    public Guid ConversationId { get; init; } = JournalSamples.ConversationId;
    public Guid MessageId { get; init; } = JournalSamples.Message;
    public ExtractionKind Kind { get; init; } = ExtractionKind.Event;
    public ClaimSubject Subject { get; init; } = ClaimSubject.Owner;
    public ClaimPolarity Polarity { get; init; } = ClaimPolarity.Negated;
    public ClaimModality Modality { get; init; } = ClaimModality.Unspecified;

    public ExtractionCandidate Build() => new(Guid.NewGuid(), Kind, "Synthetic report", Subject, Polarity,
        new(ProfileId, ConversationId, MessageId, 1, "Synthetic owner message", 0, 15), Modality);
}
