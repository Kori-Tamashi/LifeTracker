using LifeTracker.Kernel;

namespace LifeTracker.Journal.Domain;

public sealed record BehaviorPatternBinding
{
    public Guid ExtractionId { get; }
    public Guid CandidateId { get; }
    public Guid MessageId { get; }
    public int MessageRevision { get; }
    public Guid EpisodeId { get; }
    public DateOnly OccurredOn { get; }
    public BehaviorEvidenceRelation Relation { get; }

    public BehaviorPatternBinding(Guid extractionId, Guid candidateId, Guid messageId, int messageRevision,
        Guid episodeId, DateOnly occurredOn, BehaviorEvidenceRelation relation)
    {
        ExtractionId = Identifiers.RequireNonEmpty(extractionId, nameof(extractionId));
        CandidateId = Identifiers.RequireNonEmpty(candidateId, nameof(candidateId));
        MessageId = Identifiers.RequireNonEmpty(messageId, nameof(messageId));
        EpisodeId = Identifiers.RequireNonEmpty(episodeId, nameof(episodeId));
        if (messageRevision < 1 || !Enum.IsDefined(relation)) { throw new ArgumentException("Invalid evidence binding."); }
        MessageRevision = messageRevision;
        OccurredOn = occurredOn;
        Relation = relation;
    }
}

public sealed class BehaviorPattern
{
    public const int MaximumEvidence = 200;
    public Guid ProfileId { get; }
    public Guid Id { get; }
    public string Title { get; }
    public int Revision { get; }
    public IReadOnlyList<BehaviorPatternBinding> Evidence { get; }

    public BehaviorPattern(Guid profileId, Guid id, string title, int revision, IEnumerable<BehaviorPatternBinding> evidence)
    {
        ProfileId = Identifiers.RequireNonEmpty(profileId, nameof(profileId));
        Id = Identifiers.RequireNonEmpty(id, nameof(id));
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(evidence);
        if (title.EnumerateRunes().Count() > 120 || title.Any(char.IsControl) || revision < 1)
        {
            throw new ArgumentException("Invalid observation title or revision.");
        }
        var rows = evidence.ToArray();
        if (rows.Length > MaximumEvidence || rows.Any(row => row is null)
            || rows.Select(row => row.ExtractionId).Distinct().Count() != rows.Length
            || rows.Select(row => row.MessageId).Distinct().Count() != rows.Length)
        {
            throw new ArgumentException("Evidence requires unique sources within the observation limit.");
        }
        Title = title.Trim();
        Revision = revision;
        Evidence = Array.AsReadOnly(rows);
    }

    public Guid ResolveEpisode(Guid? selected, Guid proposed, DateOnly occurredOn, Guid? replacingExtractionId)
    {
        Identifiers.RequireNonEmpty(proposed, nameof(proposed));
        if (selected is null)
        {
            if (Evidence.Any(row => row.EpisodeId == proposed)) { throw new ArgumentException("A new episode requires a new identity."); }
            return proposed;
        }
        Identifiers.RequireNonEmpty(selected.Value, nameof(selected));
        var matches = Evidence.Where(row => row.EpisodeId == selected).ToArray();
        if (matches.Length == 0) { throw new ArgumentException("Episode does not belong to this observation."); }
        if (matches.Any(row => row.ExtractionId != replacingExtractionId && row.OccurredOn != occurredOn))
        {
            throw new ArgumentException("One episode must have one occurrence date.");
        }
        return selected.Value;
    }

    public BehaviorPattern Put(BehaviorPatternBinding binding, Guid? replacingExtractionId)
    {
        ArgumentNullException.ThrowIfNull(binding);
        var current = replacingExtractionId is { } id ? Evidence.SingleOrDefault(row => row.ExtractionId == id) : null;
        if (replacingExtractionId is not null && (current is null || current.MessageId != binding.MessageId
            || current.ExtractionId != binding.ExtractionId || current.CandidateId != binding.CandidateId
            || current.MessageRevision > binding.MessageRevision))
        {
            throw new ArgumentException("Correction must preserve the source and evidence identities.");
        }
        var remaining = Evidence.Where(row => row.ExtractionId != replacingExtractionId).ToArray();
        if (remaining.Any(row => row.MessageId == binding.MessageId) || remaining.Length == MaximumEvidence)
        {
            throw new InvalidOperationException("Evidence already exists or the observation is full.");
        }
        return new(ProfileId, Id, Title, checked(Revision + 1), [.. remaining, binding]);
    }
}
