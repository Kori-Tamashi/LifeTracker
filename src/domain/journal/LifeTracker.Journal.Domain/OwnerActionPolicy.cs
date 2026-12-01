namespace LifeTracker.Journal.Domain;

public enum OwnerActionDisposition
{
    MaySupportReportedAction, NotAccepted, StaleSource, NotAnEvent, OtherPerson,
    NotAffirmed, UnknownModality, NotAnOccurrence
}

/// <summary>Structural eligibility of a claim, not proof of semantic truth or a reward command.
/// Callers must supply the current stored extraction; historical snapshots are not active memory.</summary>
public static class OwnerActionPolicy
{
    public static OwnerActionDisposition Evaluate(ExtractionRevision extraction, Guid candidateId)
    {
        ArgumentNullException.ThrowIfNull(extraction);
        var candidate = extraction.Candidates.SingleOrDefault(c => c.Id == candidateId)
            ?? throw new KeyNotFoundException("Candidate does not belong to this extraction.");
        if (extraction.IsStale) { return OwnerActionDisposition.StaleSource; }
        if (extraction.Acceptance != ExtractionAcceptance.Accepted) { return OwnerActionDisposition.NotAccepted; }
        if (candidate.Kind != ExtractionKind.Event) { return OwnerActionDisposition.NotAnEvent; }
        if (candidate.Subject != ClaimSubject.Owner) { return OwnerActionDisposition.OtherPerson; }
        if (candidate.Polarity != ClaimPolarity.Affirmed) { return OwnerActionDisposition.NotAffirmed; }
        return candidate.Modality switch
        {
            ClaimModality.ReportedOccurrence => OwnerActionDisposition.MaySupportReportedAction,
            ClaimModality.Unspecified => OwnerActionDisposition.UnknownModality,
            _ => OwnerActionDisposition.NotAnOccurrence
        };
    }
}
