using LifeTracker.Journal.Application;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;
using Microsoft.Data.Sqlite;

namespace LifeTracker.Journal.Infrastructure;

public sealed partial class SqliteJournalRepository
{
    private const string BehaviorKind = "journal.behavior";
    private const string BehaviorCommand = "journal.behavior.evidence";
    private const string OwnerEvidenceManifest = "owner-confirmed-evidence-v1";
    private sealed record BindingBody(Guid ExtractionId, Guid CandidateId, Guid MessageId, int MessageRevision,
        Guid EpisodeId, DateOnly OccurredOn, BehaviorEvidenceRelation Relation);
    private sealed record BehaviorBody(int Format, string Title, BindingBody[] Evidence);

    public async Task<BehaviorEvidenceReceipt> PutAsync(BehaviorEvidenceWrite write, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(write);
        var command = write.Command;
        if (write.Fingerprint != BehaviorEvidenceValidation.Fingerprint(command) || write.PatternId == Guid.Empty
            || write.ExtractionId == Guid.Empty || write.EpisodeId == Guid.Empty
            || (command.PatternId is { } patternId && patternId != write.PatternId)
            || (command.ExtractionId is { } extractionId && extractionId != write.ExtractionId))
        {
            throw new ArgumentException("Write does not match the owner evidence command.");
        }
        try
        {
            return await store.WithConnectionAsync(async () =>
            {
                ct.ThrowIfCancellationRequested();
                await using var tx = store.Connection.BeginTransaction(deferred: false);
                var replay = await BehaviorReceiptAsync(command.ProfileId, command.IdempotencyKey, write.Fingerprint, tx, ct);
                if (replay is not null) { return replay; }
                BehaviorEvidenceValidation.RequireOccurrenceDate(command.OccurredOn, write.At);
                var sourceRows = await RowsAsync(command.ProfileId, MessageKind, command.MessageId, true, tx, ct);
                if (sourceRows.Count == 0) { throw new JournalMessageNotFoundException(); }
                var source = Message(command.ProfileId, sourceRows.Single());
                if (source.Speaker != JournalSpeaker.Owner) { throw new JournalMessageNotFoundException(); }
                if (source.Revision != command.ExpectedMessageRevision) { throw new JournalMessageRevisionConflictException(); }
                var start = source.Text.IndexOf(command.Quote, StringComparison.Ordinal);
                if (start < 0 || source.Text.IndexOf(command.Quote, start + 1, StringComparison.Ordinal) >= 0)
                {
                    throw new ArgumentException("Choose an exact, unambiguous quote from the current message.");
                }
                var currentRows = await RowsAsync(command.ProfileId, BehaviorKind, write.PatternId, true, tx, ct);
                BehaviorPattern pattern;
                if (command.PatternId is null)
                {
                    var all = await RowsAsync(command.ProfileId, BehaviorKind, null, true, tx, ct);
                    if (all.Count >= 100 || currentRows.Count != 0 || all.Any(row =>
                        Behavior(command.ProfileId, row).Title.Equals(command.Title!.Trim(), StringComparison.OrdinalIgnoreCase)))
                    {
                        throw new BehaviorEvidenceConflictException();
                    }
                    pattern = new(command.ProfileId, write.PatternId, command.Title!, 1, []);
                }
                else
                {
                    if (currentRows.Count == 0) { throw new BehaviorPatternNotFoundException(); }
                    pattern = Behavior(command.ProfileId, currentRows.Single());
                    if (pattern.Revision != command.ExpectedPatternRevision) { throw new BehaviorEvidenceConflictException(); }
                }
                var previousBinding = command.ExtractionId is { } previousId
                    ? pattern.Evidence.SingleOrDefault(binding => binding.ExtractionId == previousId)
                        ?? throw new BehaviorPatternNotFoundException()
                    : null;
                if (previousBinding is not null && previousBinding.MessageId != command.MessageId)
                {
                    throw new ArgumentException("Correction cannot move evidence to a different message.");
                }
                var episode = pattern.ResolveEpisode(command.EpisodeId, write.EpisodeId, command.OccurredOn, command.ExtractionId);
                var candidateId = previousBinding?.CandidateId ?? write.ExtractionId;
                var candidate = new ExtractionCandidate(candidateId, ExtractionKind.Event, command.Description,
                    ClaimSubject.Owner, command.Occurred ? ClaimPolarity.Affirmed : ClaimPolarity.Negated,
                    new(command.ProfileId, source.ConversationId, source.Id, source.Revision, source.Text, start, command.Quote.Length),
                    ClaimModality.ReportedOccurrence, episodeId: episode);
                var binding = new BehaviorPatternBinding(write.ExtractionId, candidateId, source.Id, source.Revision,
                    episode, command.OccurredOn, command.Contradicts ? BehaviorEvidenceRelation.Contradicts : BehaviorEvidenceRelation.Supports);
                BehaviorPattern next;
                try { next = pattern.Put(binding, command.ExtractionId); }
                catch (InvalidOperationException) { throw new BehaviorEvidenceConflictException(); }
                if (command.PatternId is null)
                {
                    next = new(command.ProfileId, write.PatternId, pattern.Title, 1, next.Evidence);
                }
                ExtractionRevision accepted;
                if (previousBinding is null)
                {
                    var proposal = ExtractionRevision.Propose(command.ProfileId, write.ExtractionId, source.ConversationId,
                        source.SourceEventId, OwnerEvidenceManifest, [candidate], write.At, inputMessageRevision: source.Revision);
                    await ValidateEvidenceAsync(proposal, true, tx, ct);
                    if (!await InsertInitialAsync(command.ProfileId, proposal.Id, ExtractionKindName, write.At,
                        "owner", "pending", Encode(Snapshot(proposal)), tx, ct)) { throw new BehaviorEvidenceConflictException(); }
                    accepted = proposal.Decide(1, ExtractionDecision.Confirm, write.At);
                    await AdvanceEvidenceAsync(proposal, accepted, tx, ct);
                }
                else
                {
                    var previous = await FindCoreAsync(command.ProfileId, write.ExtractionId, tx, ct)
                        ?? throw new InvalidDataException("Observation evidence is missing.");
                    if (previous.ModelManifestId != OwnerEvidenceManifest || previous.ConversationId != source.ConversationId
                        || previous.SourceEventId != source.SourceEventId)
                    {
                        throw new InvalidDataException("Owner evidence provenance mismatch.");
                    }
                    accepted = previous.CorrectAcceptedEvidence(previous.Revision, [candidate], source.Revision, write.At);
                    await ValidateEvidenceAsync(accepted, true, tx, ct);
                    await AdvanceEvidenceAsync(previous, accepted, tx, ct);
                }
                if (command.PatternId is null)
                {
                    if (!await InsertInitialAsync(command.ProfileId, next.Id, BehaviorKind, write.At,
                        "owner", "accepted", Encode(BehaviorSnapshot(next)), tx, ct)) { throw new BehaviorEvidenceConflictException(); }
                }
                else
                {
                    await using var update = Command("UPDATE entities SET current_revision=$next WHERE profile_id=$p AND id=$id AND kind=$kind AND current_revision=$expected;", tx,
                        ("$next", next.Revision), ("$p", Id(command.ProfileId)), ("$id", Id(next.Id)), ("$kind", BehaviorKind), ("$expected", pattern.Revision));
                    if (await update.ExecuteNonQueryAsync(ct) != 1) { throw new BehaviorEvidenceConflictException(); }
                    await InsertRevisionAsync(command.ProfileId, next.Id, next.Revision, write.At, "owner", "accepted", Encode(BehaviorSnapshot(next)), tx, ct);
                }
                var receipt = new BehaviorEvidenceReceipt(command.CommandId, next.Id, next.Revision, accepted.Id);
                await ReceiptAsync(command.ProfileId, command.CommandId, BehaviorCommand, command.IdempotencyKey,
                    write.Fingerprint, Encode(receipt), write.At, tx, ct);
                ct.ThrowIfCancellationRequested();
                await tx.CommitAsync(ct);
                return receipt;
            }, ct);
        }
        catch (SqliteException error) when (error.SqliteExtendedErrorCode is 1555 or 2067)
        {
            throw new BehaviorEvidenceConflictException();
        }
    }

    public Task<IReadOnlyList<BehaviorPatternSummary>> ListAsync(Guid profileId, CancellationToken ct) => store.WithConnectionAsync(async () =>
    {
        var rows = await RowsAsync(profileId, BehaviorKind, null, true, null, ct);
        return (IReadOnlyList<BehaviorPatternSummary>)rows.Select(row => Behavior(profileId, row))
            .OrderBy(pattern => pattern.Title, StringComparer.Ordinal).ThenBy(pattern => pattern.Id)
            .Select(pattern => new BehaviorPatternSummary(pattern.Id, pattern.Title, pattern.Revision, pattern.Evidence.Count)).ToArray();
    }, ct);

    public Task<BehaviorPatternSnapshot?> ReadAsync(Guid profileId, Guid patternId, CancellationToken ct) => store.WithConnectionAsync<BehaviorPatternSnapshot?>(async () =>
    {
        await using var tx = store.Connection.BeginTransaction(deferred: true);
        var rows = await RowsAsync(profileId, BehaviorKind, patternId, true, tx, ct);
        if (rows.Count == 0) { return null; }
        var pattern = Behavior(profileId, rows.Single());
        var evidence = new List<(BehaviorPatternBinding, ExtractionRevision, JournalMessage)>();
        foreach (var binding in pattern.Evidence)
        {
            var extraction = await FindCoreAsync(profileId, binding.ExtractionId, tx, ct)
                ?? throw new InvalidDataException("Observation evidence is missing.");
            await ValidateEvidenceAsync(extraction, !extraction.IsStale, tx, ct);
            var message = await ReadMessageAsync(profileId, binding.MessageId, null, tx, ct);
            evidence.Add((binding, extraction, message));
        }
        await tx.CommitAsync(ct);
        return new(pattern, evidence.AsReadOnly());
    }, ct);

    private async Task AdvanceEvidenceAsync(ExtractionRevision previous, ExtractionRevision next, SqliteTransaction tx, CancellationToken ct)
    {
        await using var update = Command("UPDATE entities SET current_revision=$next WHERE profile_id=$p AND id=$id AND kind=$kind AND current_revision=$expected;", tx,
            ("$next", next.Revision), ("$p", Id(next.ProfileId)), ("$id", Id(next.Id)), ("$kind", ExtractionKindName), ("$expected", previous.Revision));
        if (await update.ExecuteNonQueryAsync(ct) != 1) { throw new BehaviorEvidenceConflictException(); }
        await InsertRevisionAsync(next.ProfileId, next.Id, next.Revision, next.RecordedAt, "owner", Status(next), Encode(Snapshot(next)), tx, ct);
    }

    private async Task<BehaviorEvidenceReceipt?> BehaviorReceiptAsync(Guid profileId, string key, string fingerprint, SqliteTransaction tx, CancellationToken ct)
    {
        await using var query = Command("SELECT payload_hash,receipt_json FROM source_events WHERE profile_id=$p AND source=$source AND external_id=$key;", tx,
            ("$p", Id(profileId)), ("$source", BehaviorCommand), ("$key", key));
        await using var reader = await query.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) { return null; }
        if (reader.GetString(0) != fingerprint) { throw new BehaviorEvidenceConflictException(); }
        return Decode<BehaviorEvidenceReceipt>(reader.GetString(1));
    }

    private static BehaviorPattern Behavior(Guid profileId, Raw row)
    {
        var body = Decode<BehaviorBody>(row.Body);
        if (body.Format != 1 || row.Status != "accepted") { throw new InvalidDataException("Invalid observation envelope."); }
        return new(profileId, row.Id, body.Title, row.Revision, body.Evidence.Select(binding => new BehaviorPatternBinding(
            binding.ExtractionId, binding.CandidateId, binding.MessageId, binding.MessageRevision,
            binding.EpisodeId, binding.OccurredOn, binding.Relation)));
    }

    private static BehaviorBody BehaviorSnapshot(BehaviorPattern pattern) => new(1, pattern.Title,
        pattern.Evidence.Select(binding => new BindingBody(binding.ExtractionId, binding.CandidateId, binding.MessageId,
            binding.MessageRevision, binding.EpisodeId, binding.OccurredOn, binding.Relation)).ToArray());
}
