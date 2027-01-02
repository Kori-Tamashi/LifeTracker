using System.Text;
using System.Text.RegularExpressions;
using LifeTracker.Journal.Application;

namespace LifeTracker.Journal.Infrastructure;

public sealed partial class SqliteJournalRepository
{
    private const int MemoryVectorCacheCapacity = 4096;
    private readonly Dictionary<MemoryVectorKey, float[]> memoryVectors = new();
    private readonly Queue<MemoryVectorKey> memoryVectorOrder = new();

    private readonly record struct MemoryVectorKey(Guid Profile, Guid Extraction, int Revision, Guid Candidate);

    public async Task<IReadOnlyList<JournalSearchHit>> SearchMemoryAsync(
        Guid profileId, string query, Guid? personId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        if (query.Length > 1000) { throw new ArgumentOutOfRangeException(nameof(query)); }
        if (personId == Guid.Empty) { throw new ArgumentException("Empty person identifier.", nameof(personId)); }

        var candidates = await ReadSearchCandidatesAsync(profileId, personId, ct);
        if (candidates.Count == 0) { return []; }
        if (memoryEncoder is not null)
        {
            var scored = await ScoreMemoryAsync(memoryEncoder, query, candidates, ct);
            // Encoding runs outside SQLite; source eligibility may change while it is in flight.
            var current = await ReadSearchCandidatesAsync(profileId, personId, ct);
            var eligible = current.Select(item => (item.Hit.ExtractionId, item.Hit.Candidate.Id,
                item.Hit.Candidate.Evidence)).ToHashSet();
            return OrderSearchHits(scored.Where(item => eligible.Contains((item.Hit.ExtractionId,
                item.Hit.Candidate.Id, item.Hit.Candidate.Evidence))));
        }

        var terms = SearchTerms(query);
        var matches = new List<(JournalSearchHit Hit, string[] Terms, DateTimeOffset RecordedAt)>();
        var frequencies = terms.ToDictionary(term => term, _ => 0, StringComparer.Ordinal);
        foreach (var (hit, recordedAt) in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var tokens = SearchTerms(hit.Candidate.Content + " " + hit.Candidate.Evidence.Quote);
            var matchedTerms = terms.Where(tokens.Contains).ToArray();
            if (matchedTerms.Length == 0 && !personId.HasValue) { continue; }

            foreach (var term in matchedTerms)
            {
                frequencies[term]++;
            }

            matches.Add((hit, matchedTerms, recordedAt));
        }

        // Prefer terms that distinguish a record within the eligible search scope.
        var weights = frequencies.ToDictionary(entry => entry.Key,
            entry => Math.Log((candidates.Count + 1.0) / (entry.Value + 0.5)), StringComparer.Ordinal);
        return OrderSearchHits(matches.Select(match => (match.Hit, match.Terms.Sum(term => weights[term]), match.RecordedAt)));
    }

    private static IReadOnlyList<JournalSearchHit> OrderSearchHits(
        IEnumerable<(JournalSearchHit Hit, double Score, DateTimeOffset RecordedAt)> matches) =>
        matches.OrderByDescending(match => match.Score)
            .ThenByDescending(match => match.RecordedAt)
            .ThenBy(match => match.Hit.ExtractionId)
            .ThenBy(match => match.Hit.Candidate.Id)
            .Select(match => match.Hit)
            .DistinctBy(hit => (hit.Candidate.EpisodeId, Extraction: hit.Candidate.EpisodeId.HasValue ? null : (Guid?)hit.ExtractionId,
                Candidate: hit.Candidate.EpisodeId.HasValue ? null : (Guid?)hit.Candidate.Id))
            .Take(8)
            .ToArray();

    private async Task<List<(JournalSearchHit Hit, double Score, DateTimeOffset RecordedAt)>> ScoreMemoryAsync(
        IJournalMemoryEncoder encoder, string query,
        IReadOnlyList<(JournalSearchHit Hit, DateTimeOffset RecordedAt)> candidates, CancellationToken ct)
    {
        var queryBatch = await encoder.EncodeAsync([query], ct);
        if (queryBatch.Count != 1) { throw new InvalidDataException("Expected one query vector."); }
        var queryVector = queryBatch[0];
        var queryNorm = VectorNorm(queryVector);
        var matches = new List<(JournalSearchHit, double, DateTimeOffset)>(candidates.Count);
        foreach (var batch in candidates.Chunk(32))
        {
            ct.ThrowIfCancellationRequested();
            var vectors = await GetMemoryVectorsAsync(encoder, batch, queryVector.Length, ct);
            for (var index = 0; index < batch.Length; index++)
            {
                var vector = vectors[index];
                var norm = VectorNorm(vector);
                double dot = 0;
                for (var dimension = 0; dimension < vector.Length; dimension++)
                {
                    dot += (double)vector[dimension] * queryVector[dimension];
                }
                matches.Add((batch[index].Hit, dot / (norm * queryNorm), batch[index].RecordedAt));
            }
        }
        return matches;
    }

    private async Task<float[][]> GetMemoryVectorsAsync(IJournalMemoryEncoder encoder,
        (JournalSearchHit Hit, DateTimeOffset RecordedAt)[] batch, int dimensions, CancellationToken ct)
    {
        var vectors = new float[batch.Length][];
        var missing = new List<(int Index, MemoryVectorKey Key)>();
        lock (memoryVectors)
        {
            for (var index = 0; index < batch.Length; index++)
            {
                var hit = batch[index].Hit;
                var key = new MemoryVectorKey(hit.Candidate.Evidence.ProfileId, hit.ExtractionId, hit.Revision, hit.Candidate.Id);
                if (memoryVectors.TryGetValue(key, out var cached)) { vectors[index] = cached; }
                else { missing.Add((index, key)); }
            }
        }

        // Limit padded encoder batches when the quote may fill the model context.
        var batchSize = missing.Any(item => batch[item.Index].Hit.Candidate.Evidence.Quote.Length >= 512) ? 8 : 32;
        foreach (var group in missing.Chunk(batchSize))
        {
            var fresh = await encoder.EncodeAsync(group.Select(item => batch[item.Index].Hit.Candidate.Evidence.Quote).ToArray(), ct);
            if (fresh.Count != group.Length) { throw new InvalidDataException("Unexpected candidate vector count."); }
            for (var index = 0; index < group.Length; index++)
            {
                vectors[group[index].Index] = fresh[index];
            }
        }

        foreach (var vector in vectors)
        {
            if (vector.Length != dimensions) { throw new InvalidDataException("Mismatched embedding dimensions."); }
            _ = VectorNorm(vector);
        }

        lock (memoryVectors)
        {
            foreach (var (index, key) in missing)
            {
                if (!memoryVectors.TryAdd(key, vectors[index])) { continue; }
                memoryVectorOrder.Enqueue(key);
                if (memoryVectors.Count > MemoryVectorCacheCapacity)
                {
                    memoryVectors.Remove(memoryVectorOrder.Dequeue());
                }
            }
        }
        return vectors;
    }

    private static double VectorNorm(float[] vector)
    {
        var squared = vector.Sum(value => (double)value * value);
        if (!double.IsFinite(squared) || squared <= 0)
        {
            throw new InvalidDataException("Invalid memory embedding.");
        }
        return Math.Sqrt(squared);
    }

    private Task<List<(JournalSearchHit Hit, DateTimeOffset RecordedAt)>> ReadSearchCandidatesAsync(
        Guid profileId, Guid? personId, CancellationToken ct) =>
        store.WithConnectionAsync(async () =>
        {
            var rows = await RowsAsync(profileId, ExtractionKindName, null, currentOnly: true, null, ct);
            var candidates = new List<(JournalSearchHit Hit, DateTimeOffset RecordedAt)>();
            foreach (var row in rows.Where(row => row.Status == "accepted"))
            {
                var extraction = await ExtractionAsync(profileId, row, null, ct);
                if (!extraction.EligibleForMemory) { continue; }

                var sources = await ValidateEvidenceAsync(extraction, current: true, null, ct);
                foreach (var candidate in extraction.Candidates)
                {
                    if (personId.HasValue && candidate.PersonId != personId) { continue; }

                    var hit = new JournalSearchHit(extraction.Id, extraction.Revision, candidate)
                    {
                        Source = sources[(candidate.Evidence.MessageId, candidate.Evidence.MessageRevision)],
                    };
                    candidates.Add((hit, extraction.RecordedAt));
                }
            }
            return candidates;
        }, ct);

    private static HashSet<string> SearchTerms(string text) =>
        Regex.Matches(text.Normalize(NormalizationForm.FormC).ToLowerInvariant().Replace('ё', 'е'), @"[\p{L}\p{Nd}]+")
            .Select(match => match.Value)
            .ToHashSet(StringComparer.Ordinal);
}
