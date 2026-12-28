using System.Security.Cryptography;
using System.Text.Json;
using LifeTracker.Application.Abstractions;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;

namespace LifeTracker.Journal.Application;

public sealed record BehaviorEvidenceWrite(PutBehaviorEvidenceCommand Command, string Fingerprint,
    Guid PatternId, Guid ExtractionId, Guid EpisodeId, DateTimeOffset At);
public sealed record BehaviorPatternSnapshot(BehaviorPattern Pattern,
    IReadOnlyList<(BehaviorPatternBinding Binding, ExtractionRevision Extraction, JournalMessage Message)> Evidence);
public interface IBehaviorPatternRepository
{
    Task<BehaviorEvidenceReceipt> PutAsync(BehaviorEvidenceWrite write, CancellationToken ct);
    Task<IReadOnlyList<BehaviorPatternSummary>> ListAsync(Guid profileId, CancellationToken ct);
    Task<BehaviorPatternSnapshot?> ReadAsync(Guid profileId, Guid patternId, CancellationToken ct);
}

public static class BehaviorEvidenceValidation
{
    public static string Fingerprint(PutBehaviorEvidenceCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.ProfileId == Guid.Empty || command.CommandId == Guid.Empty || command.MessageId == Guid.Empty
            || command.ExpectedMessageRevision < 1 || command.PatternId == Guid.Empty || command.ExtractionId == Guid.Empty
            || command.EpisodeId == Guid.Empty
            || (command.PatternId is null && (command.ExpectedPatternRevision is not null || command.Title is null || command.ExtractionId is not null))
            || (command.PatternId is not null && (command.ExpectedPatternRevision is null or < 1 || command.Title is not null)))
        {
            throw new ArgumentException("Invalid observation command, revision or occurrence date.");
        }
        if (string.IsNullOrWhiteSpace(command.IdempotencyKey) || command.IdempotencyKey.Length is < 8 or > 128
            || command.IdempotencyKey.Any(char.IsControl)) { throw new ArgumentException("Invalid idempotency key."); }
        JournalMessage.ValidateText(command.Description);
        JournalMessage.ValidateText(command.Quote);
        if (command.Description.EnumerateRunes().Count() > 500 || command.Quote.EnumerateRunes().Count() > 1000)
        {
            throw new ArgumentException("Event description or quote is too long.");
        }
        if (command.Title is { } title) { _ = new BehaviorPattern(command.ProfileId, Guid.NewGuid(), title, 1, []); }
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Operation = "journal-behavior-evidence-v1",
            command.ProfileId,
            command.PatternId,
            command.ExpectedPatternRevision,
            command.Title,
            command.MessageId,
            command.ExpectedMessageRevision,
            command.ExtractionId,
            command.Description,
            command.Quote,
            command.OccurredOn,
            command.EpisodeId,
            command.Occurred,
            command.Contradicts
        })));
    }

    public static DateOnly MoscowDay(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(3)).DateTime);

    public static void RequireOccurrenceDate(DateOnly occurredOn, DateTimeOffset now)
    {
        if (occurredOn > MoscowDay(now)) { throw new ArgumentException("The event date cannot be in the future."); }
    }
}

public sealed class PutBehaviorEvidenceHandler(IBehaviorPatternRepository repository, IUtcClock clock) : IPutBehaviorEvidence
{
    public Task<BehaviorEvidenceReceipt> ExecuteAsync(PutBehaviorEvidenceCommand command, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var now = clock.UtcNow;
        var fingerprint = BehaviorEvidenceValidation.Fingerprint(command);
        return repository.PutAsync(new(command, fingerprint, command.PatternId ?? Guid.NewGuid(),
            command.ExtractionId ?? Guid.NewGuid(), Guid.NewGuid(), now), ct);
    }
}

public sealed class ReadBehaviorPatternsQuery(IBehaviorPatternRepository repository, IUtcClock clock) : IReadBehaviorPatterns
{
    public Task<IReadOnlyList<BehaviorPatternSummary>> ListAsync(Guid profileId, CancellationToken ct = default)
    {
        if (profileId == Guid.Empty) { throw new ArgumentException("A profile is required."); }
        return repository.ListAsync(profileId, ct);
    }

    public async Task<BehaviorPatternRecord> GetAsync(Guid profileId, Guid patternId, CancellationToken ct = default)
    {
        if (profileId == Guid.Empty || patternId == Guid.Empty) { throw new ArgumentException("Invalid observation identity."); }
        var snapshot = await repository.ReadAsync(profileId, patternId, ct) ?? throw new BehaviorPatternNotFoundException();
        if (snapshot.Pattern.ProfileId != profileId || snapshot.Pattern.Id != patternId
            || snapshot.Evidence.Count != snapshot.Pattern.Evidence.Count
            || snapshot.Evidence.Select(item => item.Binding.ExtractionId).Distinct().Count() != snapshot.Evidence.Count)
        {
            throw new InvalidOperationException("Repository returned an inconsistent observation scope.");
        }
        foreach (var item in snapshot.Evidence)
        {
            var candidate = item.Extraction.Candidates.SingleOrDefault(candidate => candidate.Id == item.Binding.CandidateId);
            if (!snapshot.Pattern.Evidence.Contains(item.Binding) || item.Extraction.ProfileId != profileId
                || item.Extraction.Id != item.Binding.ExtractionId || item.Message.ProfileId != profileId
                || item.Message.Id != item.Binding.MessageId || candidate is null
                || candidate.EpisodeId != item.Binding.EpisodeId || candidate.Evidence.MessageId != item.Binding.MessageId
                || candidate.Evidence.MessageRevision != item.Binding.MessageRevision
                || (!item.Extraction.IsStale && item.Message.Revision != item.Binding.MessageRevision))
            {
                throw new InvalidOperationException("Repository returned inconsistent evidence lineage.");
            }
        }
        var evidence = snapshot.Evidence.Select(item => new BehaviorEvidence(item.Extraction,
            item.Binding.CandidateId, item.Binding.OccurredOn, item.Binding.Relation)).ToArray();
        var assessment = BehaviorEvidencePolicy.Evaluate(profileId, evidence, BehaviorEvidenceValidation.MoscowDay(clock.UtcNow));
        var records = snapshot.Evidence.Select(item =>
        {
            var candidate = item.Extraction.Candidates.Single(candidate => candidate.Id == item.Binding.CandidateId);
            var excluded = assessment.Excluded.SingleOrDefault(value => value.Source.ExtractionId == item.Extraction.Id
                && value.Source.CandidateId == candidate.Id);
            var reason = excluded?.Reason switch
            {
                BehaviorEvidenceExclusion.IneligibleClaim => "ineligible_claim",
                BehaviorEvidenceExclusion.UnknownEpisodeOrDate => "unknown_episode_or_date",
                BehaviorEvidenceExclusion.FutureDate => "future_date",
                BehaviorEvidenceExclusion.ConflictingEpisodeDate => "conflicting_episode_date",
                BehaviorEvidenceExclusion.ContradictedEpisode => "contradicted_episode",
                _ => null
            };
            return new BehaviorEvidenceRecord(item.Extraction.Id, item.Binding.EpisodeId, item.Binding.MessageId,
                candidate.Evidence.MessageRevision, item.Message.Revision, candidate.Content, candidate.Evidence.Quote,
                item.Binding.OccurredOn, item.Binding.Relation == BehaviorEvidenceRelation.Supports ? "supports" : "contradicts",
                candidate.Polarity == ClaimPolarity.Affirmed, item.Extraction.IsStale, reason);
        }).ToArray();
        return new(patternId, snapshot.Pattern.Title, snapshot.Pattern.Revision,
            new(assessment.Status switch { BehaviorEvidenceStatus.Supported => "supported", BehaviorEvidenceStatus.Disputed => "disputed", _ => "insufficient_evidence" },
                assessment.Confidence.ToString().ToLowerInvariant(), assessment.IndependentEpisodes, assessment.CalendarDays,
                assessment.HasContradictions), Array.AsReadOnly(records));
    }
}
