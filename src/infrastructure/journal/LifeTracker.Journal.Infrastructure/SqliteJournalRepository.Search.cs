using System.Text;
using System.Text.RegularExpressions;
using LifeTracker.Journal.Application;

namespace LifeTracker.Journal.Infrastructure;

public sealed partial class SqliteJournalRepository
{
    public Task<IReadOnlyList<JournalSearchHit>> SearchMemoryAsync(
        Guid profileId, string query, Guid? personId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        if (query.Length > 1000) { throw new ArgumentOutOfRangeException(nameof(query)); }
        if (personId == Guid.Empty) { throw new ArgumentException("Empty person identifier.", nameof(personId)); }

        var terms = SearchTerms(query);
        return store.WithConnectionAsync<IReadOnlyList<JournalSearchHit>>(async () =>
        {
            var rows = await RowsAsync(profileId, ExtractionKindName, null, currentOnly: true, null, ct);
            var matches = new List<(JournalSearchHit Hit, int Score, DateTimeOffset RecordedAt)>();
            foreach (var row in rows.Where(row => row.Status == "accepted"))
            {
                var extraction = await ExtractionAsync(profileId, row, null, ct);
                if (!extraction.EligibleForMemory) { continue; }

                await ValidateEvidenceAsync(extraction, current: true, null, ct);
                foreach (var candidate in extraction.Candidates)
                {
                    if (personId.HasValue && candidate.PersonId != personId) { continue; }

                    var tokens = SearchTerms(candidate.Content + " " + candidate.Evidence.Quote);
                    var score = tokens.Count(terms.Contains);
                    if (score == 0 && !personId.HasValue) { continue; }

                    matches.Add((new JournalSearchHit(extraction.Id, extraction.Revision, candidate),
                        score, extraction.RecordedAt));
                }
            }
            return matches.OrderByDescending(match => match.Score)
                .ThenByDescending(match => match.RecordedAt)
                .ThenBy(match => match.Hit.ExtractionId)
                .ThenBy(match => match.Hit.Candidate.Id)
                .Select(match => match.Hit)
                .DistinctBy(hit => (hit.Candidate.EpisodeId, Extraction: hit.Candidate.EpisodeId.HasValue ? null : (Guid?)hit.ExtractionId,
                    Candidate: hit.Candidate.EpisodeId.HasValue ? null : (Guid?)hit.Candidate.Id))
                .Take(8)
                .ToArray();
        }, ct);
    }

    private static HashSet<string> SearchTerms(string text) =>
        Regex.Matches(text.Normalize(NormalizationForm.FormC).ToLowerInvariant().Replace('ё', 'е'), @"[\p{L}\p{Nd}]+")
            .Select(match => match.Value)
            .ToHashSet(StringComparer.Ordinal);
}
