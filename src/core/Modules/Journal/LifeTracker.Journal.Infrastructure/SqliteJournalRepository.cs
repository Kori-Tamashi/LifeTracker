using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LifeTracker.Infrastructure.Shared;
using LifeTracker.Journal.Application;
using LifeTracker.Journal.Domain;
using Microsoft.Data.Sqlite;

namespace LifeTracker.Journal.Infrastructure;

/// <summary>Journal envelopes use the existing shared revision/source-event schema; no runtime DDL or second database.</summary>
public sealed class SqliteJournalRepository(SqliteStore store) : IJournalRepository, IExtractionReviewRepository
{
    private const string ConversationKind = "journal.conversation";
    private const string MessageKind = "journal.message";
    private const string ExtractionKindName = "journal.extraction";
    private static readonly JsonSerializerOptions Json = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true
    };
    private sealed record ConversationBody(int Format, string Title, DateTimeOffset OpenedAt);
    private sealed record MessageBody(int Format, Guid ConversationId, Guid SourceEventId, JournalSpeaker Speaker, string Text, DateTimeOffset RecordedAt);
    private sealed record CandidateBody(Guid Id, ExtractionKind Kind, string Content, ClaimSubject Subject, ClaimPolarity Polarity,
        Guid MessageId, int MessageRevision, int Start, int Length, string Quote);
    private sealed record ExtractionBody(int Format, Guid ConversationId, Guid SourceEventId, string ModelManifestId,
        DateTimeOffset RecordedAt, ExtractionAcceptance Acceptance, ExtractionReviewKind ReviewKind, bool IsStale, CandidateBody[] Candidates);
    private sealed record Raw(Guid Id, int Revision, string Status, string Body);
    private sealed record WriteReceipt(Guid EntityId, Guid ConversationId);

    public Task SaveConversationAsync(Conversation conversation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        return WriteAsync(async tx =>
        {
            await InsertInitialAsync(conversation.ProfileId, conversation.Id, ConversationKind, conversation.OpenedAt,
                "owner", "accepted", Encode(new ConversationBody(1, conversation.Title, conversation.OpenedAt)), tx, ct);
        }, ct);
    }

    public Task AppendMessageAsync(JournalMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return WriteAsync(async tx =>
        {
            await RequireConversationAsync(message.ProfileId, message.ConversationId, tx, ct);
            var body = Encode(new MessageBody(1, message.ConversationId, message.SourceEventId, message.Speaker, message.Text, message.RecordedAt));
            var inserted = await InsertInitialAsync(message.ProfileId, message.Id, MessageKind, message.RecordedAt,
                message.Speaker == JournalSpeaker.Owner ? "owner" : "assistant", "accepted", body, tx, ct);
            if (inserted)
            {
                await ReceiptAsync(message.ProfileId, message.SourceEventId, MessageKind, message.Id.ToString("D"), Hash(body),
                    Encode(new WriteReceipt(message.Id, message.ConversationId)), message.RecordedAt, tx, ct);
            }
        }, ct);
    }

    public Task SaveProposalAsync(ExtractionRevision proposal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        if (proposal.Revision != 1 || proposal.IsStale) { throw new ArgumentException("Only an initial proposal can be inserted.", nameof(proposal)); }
        return WriteAsync(async tx =>
        {
            await RequireConversationAsync(proposal.ProfileId, proposal.ConversationId, tx, ct);
            await using var origin = Command("SELECT receipt_json FROM source_events WHERE profile_id=$p AND id=$id AND source=$kind;", tx,
                ("$p", Id(proposal.ProfileId)), ("$id", Id(proposal.SourceEventId)), ("$kind", MessageKind));
            var sourceReceipt = await origin.ExecuteScalarAsync(ct) as string
                ?? throw new InvalidOperationException("Extraction input message event is missing.");
            var input = Decode<WriteReceipt>(sourceReceipt);
            if (input.ConversationId != proposal.ConversationId) { throw new InvalidOperationException("Input event is outside this conversation."); }
            var inputMessage = await ReadMessageAsync(proposal.ProfileId, input.EntityId, null, tx, ct);
            if (inputMessage.Speaker != JournalSpeaker.Owner) { throw new InvalidOperationException("Assistant messages are not owner evidence."); }
            await ValidateEvidenceAsync(proposal, current: true, tx, ct);
            var body = Encode(Snapshot(proposal));
            if (await InsertInitialAsync(proposal.ProfileId, proposal.Id, ExtractionKindName, proposal.RecordedAt, "ai", Status(proposal), body, tx, ct))
            {
                await ReceiptAsync(proposal.ProfileId, proposal.Id, ExtractionKindName, Id(proposal.Id), Hash(body),
                    Encode(new WriteReceipt(proposal.Id, proposal.ConversationId)), proposal.RecordedAt, tx, ct);
            }
        }, ct);
    }

    public Task<ExtractionReviewReceipt?> FindReceiptAsync(Guid profileId, Guid extractionId, string idempotencyKey,
        string fingerprint, CancellationToken ct) => store.WithConnectionAsync(() => FindReceiptCoreAsync(profileId, extractionId, idempotencyKey, fingerprint, null, ct), ct);

    public Task<ExtractionRevision?> FindAsync(Guid profileId, Guid extractionId, CancellationToken ct) =>
        store.WithConnectionAsync(() => FindCoreAsync(profileId, extractionId, null, ct), ct);

    public Task<ExtractionReviewReceipt> CommitAsync(ExtractionReviewCommit commit, CancellationToken ct) => store.WithConnectionAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(commit);
        ct.ThrowIfCancellationRequested();
        await using var tx = store.Connection.BeginTransaction(deferred: false);
        var previous = await FindReceiptCoreAsync(commit.ProfileId, commit.Updated.Id, commit.IdempotencyKey, commit.Fingerprint, tx, ct);
        if (previous is not null) { return previous; }
        var current = await FindCoreAsync(commit.ProfileId, commit.Updated.Id, tx, ct)
            ?? throw new KeyNotFoundException("Extraction not found in this profile.");
        var decision = commit.Updated.ReviewKind switch
        {
            ExtractionReviewKind.Confirmed => ExtractionDecision.Confirm,
            ExtractionReviewKind.Edited => ExtractionDecision.Edit,
            ExtractionReviewKind.Rejected => ExtractionDecision.Reject,
            _ => throw new ArgumentException("Not a review transition.", nameof(commit))
        };
        var expected = current.Decide(commit.ExpectedRevision, decision, commit.Updated.RecordedAt,
            decision == ExtractionDecision.Edit ? commit.Updated.Candidates : null);
        if (Encode(Snapshot(expected)) != Encode(Snapshot(commit.Updated)) || commit.Updated.ProfileId != commit.ProfileId
            || commit.Updated.Revision != expected.Revision || commit.Receipt.ExtractionId != expected.Id
            || commit.Receipt.Revision != expected.Revision || commit.Receipt.Acceptance != expected.Acceptance
            || commit.Receipt.CommandId == Guid.Empty || string.IsNullOrWhiteSpace(commit.IdempotencyKey)
            || string.IsNullOrWhiteSpace(commit.Fingerprint))
        {
            throw new ArgumentException("Review commit does not match the transition.", nameof(commit));
        }
        await ValidateEvidenceAsync(expected, current: true, tx, ct);
        await using (var pointer = Command("UPDATE entities SET current_revision=$next WHERE profile_id=$p AND id=$id AND kind=$kind AND current_revision=$expected;", tx,
            ("$next", expected.Revision), ("$p", Id(commit.ProfileId)), ("$id", Id(expected.Id)), ("$kind", ExtractionKindName), ("$expected", commit.ExpectedRevision)))
        {
            if (await pointer.ExecuteNonQueryAsync(ct) != 1) { throw new InvalidOperationException("Extraction revision changed."); }
        }
        await InsertRevisionAsync(expected.ProfileId, expected.Id, expected.Revision, expected.RecordedAt, "owner", Status(expected), Encode(Snapshot(expected)), tx, ct);
        await ReceiptAsync(expected.ProfileId, commit.Receipt.CommandId, ReviewScope(expected.Id), commit.IdempotencyKey,
            commit.Fingerprint, Encode(commit.Receipt), expected.RecordedAt, tx, ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return commit.Receipt;
    }, ct);

    public Task<IReadOnlyList<JournalMessage>> ReadMessagesAsync(Guid profileId, Guid conversationId, CancellationToken ct = default) => store.WithConnectionAsync(async () =>
    {
        await RequireConversationAsync(profileId, conversationId, null, ct);
        var rows = await RowsAsync(profileId, MessageKind, null, currentOnly: true, null, ct);
        return (IReadOnlyList<JournalMessage>)rows.Select(row => Message(profileId, row)).Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.RecordedAt).ThenBy(m => m.Id).ToArray();
    }, ct);

    public Task<IReadOnlyList<ExtractionRevision>> ReadHistoryAsync(Guid profileId, Guid extractionId, CancellationToken ct = default) => store.WithConnectionAsync(async () =>
    {
        var rows = await RowsAsync(profileId, ExtractionKindName, extractionId, currentOnly: false, null, ct);
        var history = new List<ExtractionRevision>();
        foreach (var row in rows) { history.Add(await ExtractionAsync(profileId, row, null, ct)); }
        return (IReadOnlyList<ExtractionRevision>)history.AsReadOnly();
    }, ct);

    public Task<IReadOnlyList<ExtractionRevision>> ReadMemoryAsync(Guid profileId, Guid conversationId, CancellationToken ct = default) => store.WithConnectionAsync(async () =>
    {
        await RequireConversationAsync(profileId, conversationId, null, ct);
        var rows = await RowsAsync(profileId, ExtractionKindName, null, currentOnly: true, null, ct);
        var result = new List<ExtractionRevision>();
        foreach (var row in rows)
        {
            var item = await ExtractionAsync(profileId, row, null, ct);
            if (item.ConversationId == conversationId && item.EligibleForMemory)
            {
                await ValidateEvidenceAsync(item, current: true, null, ct);
                result.Add(item);
            }
        }
        return (IReadOnlyList<ExtractionRevision>)result.AsReadOnly();
    }, ct);

    private Task WriteAsync(Func<SqliteTransaction, Task> action, CancellationToken ct) => store.WithConnectionAsync(async () =>
    {
        ct.ThrowIfCancellationRequested();
        await using var tx = store.Connection.BeginTransaction(deferred: false);
        await action(tx);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(ct);
        return true;
    }, ct);

    private async Task<bool> InsertInitialAsync(Guid profile, Guid id, string kind, DateTimeOffset at, string actor, string status,
        string body, SqliteTransaction tx, CancellationToken ct)
    {
        var existing = await RowsAsync(profile, kind, id, currentOnly: false, tx, ct);
        if (existing.Count > 0)
        {
            if (existing[0].Revision == 1 && existing[0].Body == body) { return false; }
            throw new InvalidOperationException("Entity ID already has another payload.");
        }
        await using var insert = Command("INSERT INTO entities(profile_id,id,kind,current_revision) VALUES($p,$id,$kind,1);", tx,
            ("$p", Id(profile)), ("$id", Id(id)), ("$kind", kind));
        await insert.ExecuteNonQueryAsync(ct);
        await InsertRevisionAsync(profile, id, 1, at, actor, status, body, tx, ct);
        return true;
    }

    private async Task InsertRevisionAsync(Guid profile, Guid id, int revision, DateTimeOffset at, string actor, string status,
        string body, SqliteTransaction tx, CancellationToken ct)
    {
        await using var command = Command("INSERT INTO revisions(profile_id,entity_id,revision,recorded_ms,actor,status,body_json) VALUES($p,$id,$revision,$at,$actor,$status,$body);", tx,
            ("$p", Id(profile)), ("$id", Id(id)), ("$revision", revision), ("$at", at.ToUnixTimeMilliseconds()), ("$actor", actor), ("$status", status), ("$body", body));
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task ReceiptAsync(Guid profile, Guid commandId, string source, string key, string fingerprint, string receipt,
        DateTimeOffset at, SqliteTransaction tx, CancellationToken ct)
    {
        await using var command = Command("INSERT INTO source_events(profile_id,id,source,external_id,payload_hash,received_ms,state,receipt_json) VALUES($p,$id,$source,$key,$hash,$at,'completed',$receipt);", tx,
            ("$p", Id(profile)), ("$id", Id(commandId)), ("$source", source), ("$key", key), ("$hash", fingerprint), ("$at", at.ToUnixTimeMilliseconds()), ("$receipt", receipt));
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task<ExtractionReviewReceipt?> FindReceiptCoreAsync(Guid profile, Guid extraction, string key, string fingerprint, SqliteTransaction? tx, CancellationToken ct)
    {
        await using var command = Command("SELECT payload_hash,receipt_json FROM source_events WHERE profile_id=$p AND source=$source AND external_id=$key;", tx,
            ("$p", Id(profile)), ("$source", ReviewScope(extraction)), ("$key", key));
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) { return null; }
        if (reader.GetString(0) != fingerprint) { throw new InvalidOperationException("Review idempotency conflict."); }
        return Decode<ExtractionReviewReceipt>(reader.GetString(1));
    }

    private async Task<ExtractionRevision?> FindCoreAsync(Guid profile, Guid id, SqliteTransaction? tx, CancellationToken ct)
    {
        var rows = await RowsAsync(profile, ExtractionKindName, id, currentOnly: true, tx, ct);
        return rows.Count == 0 ? null : await ExtractionAsync(profile, rows.Single(), tx, ct);
    }

    private async Task RequireConversationAsync(Guid profile, Guid id, SqliteTransaction? tx, CancellationToken ct)
    {
        var rows = await RowsAsync(profile, ConversationKind, id, currentOnly: true, tx, ct);
        if (rows.Count != 1) { throw new KeyNotFoundException("Conversation not found in this profile."); }
        var body = Decode<ConversationBody>(rows[0].Body);
        if (body.Format != 1) { throw new InvalidDataException("Unsupported conversation envelope."); }
    }

    private async Task<JournalMessage> ReadMessageAsync(Guid profile, Guid id, int? revision, SqliteTransaction? tx, CancellationToken ct)
    {
        var rows = await RowsAsync(profile, MessageKind, id, revision is null, tx, ct);
        var row = rows.SingleOrDefault(r => revision is null || r.Revision == revision)
            ?? throw new InvalidOperationException("Evidence message revision is missing.");
        return Message(profile, row);
    }

    private static JournalMessage Message(Guid profile, Raw row)
    {
        var b = Decode<MessageBody>(row.Body);
        if (b.Format != 1) { throw new InvalidDataException("Unsupported message envelope."); }
        return new(profile, row.Id, b.ConversationId, b.SourceEventId, b.Speaker, b.Text, b.RecordedAt);
    }

    private async Task ValidateEvidenceAsync(ExtractionRevision extraction, bool current, SqliteTransaction? tx, CancellationToken ct)
    {
        foreach (var candidate in extraction.Candidates)
        {
            var span = candidate.Evidence;
            var message = await ReadMessageAsync(extraction.ProfileId, span.MessageId, current ? null : span.MessageRevision, tx, ct);
            var rows = await RowsAsync(extraction.ProfileId, MessageKind, span.MessageId, currentOnly: true, tx, ct);
            if ((current && rows.Single().Revision != span.MessageRevision) || message.Speaker != JournalSpeaker.Owner
                || message.ConversationId != extraction.ConversationId)
            {
                throw new InvalidOperationException("Evidence is stale or outside the owner conversation.");
            }
            var actual = new EvidenceSpan(extraction.ProfileId, extraction.ConversationId, span.MessageId, span.MessageRevision, message.Text, span.Start, span.Length);
            if (actual.Quote != span.Quote) { throw new InvalidOperationException("Evidence quote differs from the stored source."); }
        }
    }

    private async Task<ExtractionRevision> ExtractionAsync(Guid profile, Raw row, SqliteTransaction? tx, CancellationToken ct)
    {
        var b = Decode<ExtractionBody>(row.Body);
        if (b.Format != 1 || b.Candidates is null) { throw new InvalidDataException("Unsupported extraction envelope."); }
        var candidates = new List<ExtractionCandidate>();
        foreach (var c in b.Candidates)
        {
            var message = await ReadMessageAsync(profile, c.MessageId, c.MessageRevision, tx, ct);
            if (message.Speaker != JournalSpeaker.Owner || message.ConversationId != b.ConversationId) { throw new InvalidDataException("Stored evidence source mismatch."); }
            var evidence = new EvidenceSpan(profile, b.ConversationId, c.MessageId, c.MessageRevision, message.Text, c.Start, c.Length);
            if (evidence.Quote != c.Quote) { throw new InvalidDataException("Stored evidence quote mismatch."); }
            candidates.Add(new(c.Id, c.Kind, c.Content, c.Subject, c.Polarity, evidence));
        }
        var result = ExtractionRevision.Rehydrate(profile, row.Id, b.ConversationId, b.SourceEventId, b.ModelManifestId,
            row.Revision, b.RecordedAt, b.Acceptance, b.ReviewKind, b.IsStale, candidates);
        if (row.Status != Status(result)) { throw new InvalidDataException("Stored extraction status mismatch."); }
        return result;
    }

    private async Task<List<Raw>> RowsAsync(Guid profile, string kind, Guid? id, bool currentOnly, SqliteTransaction? tx, CancellationToken ct)
    {
        await using var command = Command("""
            SELECT e.id,r.revision,r.status,r.body_json FROM entities e
            JOIN revisions r ON r.profile_id=e.profile_id AND r.entity_id=e.id
            WHERE e.profile_id=$p AND e.kind=$kind AND ($id IS NULL OR e.id=$id)
            AND ($current=0 OR r.revision=e.current_revision) ORDER BY e.id,r.revision;
            """, tx, ("$p", Id(profile)), ("$kind", kind), ("$id", id is null ? DBNull.Value : Id(id.Value)), ("$current", currentOnly ? 1 : 0));
        var result = new List<Raw>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) { result.Add(new(Guid.Parse(reader.GetString(0)), reader.GetInt32(1), reader.GetString(2), reader.GetString(3))); }
        return result;
    }

    private SqliteCommand Command(string sql, SqliteTransaction? tx, params (string Name, object Value)[] args)
    {
        var command = store.Connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in args) { command.Parameters.AddWithValue(name, value); }
        return command;
    }
    private static ExtractionBody Snapshot(ExtractionRevision r) => new(1, r.ConversationId, r.SourceEventId, r.ModelManifestId,
        r.RecordedAt, r.Acceptance, r.ReviewKind, r.IsStale, r.Candidates.Select(c => new CandidateBody(c.Id, c.Kind, c.Content,
            c.Subject, c.Polarity, c.Evidence.MessageId, c.Evidence.MessageRevision, c.Evidence.Start, c.Evidence.Length, c.Evidence.Quote)).ToArray());
    private static string Status(ExtractionRevision r) => r.IsStale ? "stale" : r.Acceptance.ToString().ToLowerInvariant();
    private static string ReviewScope(Guid id) => "journal.review:" + Id(id);
    private static string Id(Guid id) => id != Guid.Empty ? id.ToString("D") : throw new ArgumentException("Empty identifier.");
    private static string Hash(string body) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
    private static string Encode<T>(T value) => JsonSerializer.Serialize(value, Json);
    private static T Decode<T>(string body) => JsonSerializer.Deserialize<T>(body, Json) ?? throw new InvalidDataException("Missing Journal envelope.");
}
