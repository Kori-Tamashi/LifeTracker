namespace LifeTracker.Journal.Domain;

public enum BehaviorEvidenceRelation { Supports, Contradicts }
public enum BehaviorEvidenceStatus { InsufficientEvidence, Supported, Disputed }
public enum EvidenceConfidence { Low, Medium, High }
public enum BehaviorEvidenceExclusion { IneligibleClaim, UnknownEpisodeOrDate, FutureDate, ConflictingEpisodeDate, ContradictedEpisode }

/// <summary>Relation and occurrence date must be established upstream, not guessed from quote text.</summary>
public sealed record BehaviorEvidence(ExtractionRevision Extraction, Guid CandidateId,
    DateOnly? OccurredOn, BehaviorEvidenceRelation Relation);
public sealed record BehaviorEvidenceReference(Guid ExtractionId, int Revision, Guid CandidateId);
public sealed record ExcludedBehaviorEvidence(BehaviorEvidenceReference Source, BehaviorEvidenceExclusion Reason);
public sealed record BehaviorEvidenceAssessment(BehaviorEvidenceStatus Status, EvidenceConfidence Confidence,
    int IndependentEpisodes, int CalendarDays, bool HasContradictions,
    IReadOnlyList<BehaviorEvidenceReference> Sources, IReadOnlyList<BehaviorEvidenceReference> ContradictingSources,
    IReadOnlyList<ExcludedBehaviorEvidence> Excluded);

/// <summary>BR-04 sufficiency only; neither semantic verification nor a personality diagnosis.
/// Supply current stored extractions for one proposed behavior in one profile, with Moscow occurrence dates.</summary>
public static class BehaviorEvidencePolicy
{
    public static BehaviorEvidenceAssessment Evaluate(Guid profileId, IEnumerable<BehaviorEvidence> evidence,
        DateOnly today)
    {
        if (profileId == Guid.Empty) { throw new ArgumentException("A profile is required.", nameof(profileId)); }
        ArgumentNullException.ThrowIfNull(evidence);
        var rows = evidence.ToArray();
        if (rows.Any(row => row is null || row.Extraction is null || row.Extraction.ProfileId != profileId
            || !Enum.IsDefined(row.Relation)))
        {
            throw new ArgumentException("Evidence must belong to one profile with a valid relation.", nameof(evidence));
        }
        if (rows.GroupBy(row => row.Extraction.Id).Any(group => group.Select(row => row.Extraction.Revision).Distinct().Count() != 1)
            || rows.GroupBy(Source).Any(group => group.Select(row => (row.OccurredOn, row.Relation)).Distinct().Count() != 1))
        {
            throw new ArgumentException("Conflicting source snapshots or annotations must be resolved first.", nameof(evidence));
        }
        var excluded = new List<ExcludedBehaviorEvidence>();
        var eligible = new List<(BehaviorEvidence Row, ExtractionCandidate Claim)>();
        foreach (var row in rows.DistinctBy(Source))
        {
            var claim = row.Extraction.Candidates.SingleOrDefault(candidate => candidate.Id == row.CandidateId)
                ?? throw new ArgumentException("Candidate does not belong to the extraction.", nameof(evidence));
            if (!row.Extraction.EligibleForMemory || claim.Kind != ExtractionKind.Event
                || claim.Subject != ClaimSubject.Owner || claim.Polarity == ClaimPolarity.Uncertain
                || claim.Modality != ClaimModality.ReportedOccurrence)
            {
                excluded.Add(new(Source(row), BehaviorEvidenceExclusion.IneligibleClaim));
            }
            else if (row.OccurredOn > today)
            {
                excluded.Add(new(Source(row), BehaviorEvidenceExclusion.FutureDate));
            }
            else
            {
                eligible.Add((row, claim));
            }
        }
        var contradictions = eligible.Any(item => item.Row.Relation == BehaviorEvidenceRelation.Contradicts);
        var contradictedEpisodes = eligible.Where(item => item.Row.Relation == BehaviorEvidenceRelation.Contradicts)
            .Select(item => item.Claim.EpisodeId).ToHashSet();
        var sources = new List<BehaviorEvidenceReference>();
        var days = new HashSet<DateOnly>();
        var episodes = 0;
        foreach (var item in eligible.Where(item => item.Claim.EpisodeId is null || item.Row.OccurredOn is null))
        {
            excluded.Add(new(Source(item.Row), BehaviorEvidenceExclusion.UnknownEpisodeOrDate));
        }
        foreach (var episode in eligible.Where(item => item.Claim.EpisodeId is not null && item.Row.OccurredOn is not null)
            .GroupBy(item => item.Claim.EpisodeId))
        {
            if (episode.Select(item => item.Row.OccurredOn).Distinct().Count() != 1)
            {
                excluded.AddRange(episode.Select(item => new ExcludedBehaviorEvidence(Source(item.Row), BehaviorEvidenceExclusion.ConflictingEpisodeDate)));
                continue;
            }
            if (contradictedEpisodes.Contains(episode.Key))
            {
                excluded.AddRange(episode.Where(item => item.Row.Relation == BehaviorEvidenceRelation.Supports)
                    .Select(item => new ExcludedBehaviorEvidence(Source(item.Row), BehaviorEvidenceExclusion.ContradictedEpisode)));
                continue;
            }
            episodes++;
            days.Add(episode.First().Row.OccurredOn!.Value);
            sources.AddRange(episode.Select(item => Source(item.Row)));
        }
        var enough = episodes >= 3 && days.Count >= 2;
        var status = contradictions ? BehaviorEvidenceStatus.Disputed
            : enough ? BehaviorEvidenceStatus.Supported : BehaviorEvidenceStatus.InsufficientEvidence;
        var confidence = status != BehaviorEvidenceStatus.Supported ? EvidenceConfidence.Low
            : episodes >= 5 && days.Count >= 3 ? EvidenceConfidence.High : EvidenceConfidence.Medium;
        return new(status, confidence, episodes, days.Count, contradictions,
            Array.AsReadOnly(sources.OrderBy(source => source.ExtractionId).ThenBy(source => source.CandidateId).ToArray()),
            Array.AsReadOnly(eligible.Where(item => item.Row.Relation == BehaviorEvidenceRelation.Contradicts)
                .Select(item => Source(item.Row)).OrderBy(source => source.ExtractionId).ThenBy(source => source.CandidateId).ToArray()),
            Array.AsReadOnly(excluded.OrderBy(item => item.Source.ExtractionId).ThenBy(item => item.Source.CandidateId).ToArray()));
    }

    private static BehaviorEvidenceReference Source(BehaviorEvidence row) => new(row.Extraction.Id, row.Extraction.Revision, row.CandidateId);
}
