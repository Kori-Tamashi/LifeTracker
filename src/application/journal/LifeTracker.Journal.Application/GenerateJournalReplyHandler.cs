using LifeTracker.Application.Abstractions;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;

namespace LifeTracker.Journal.Application;

public sealed record JournalReplyRequest(string OwnerText, IReadOnlyList<JournalSearchHit> Memory);

public interface IJournalReplyGenerator
{
    Task<string> GenerateAsync(JournalReplyRequest request, CancellationToken ct);
}

public sealed class GenerateJournalReplyHandler(
    IJournalTextRepository textRepository, IJournalReplyRepository journal,
    IJournalReplyGenerator generator, IUtcClock clock) : IGenerateJournalReply
{
    public async Task<JournalTextRecord?> GenerateAsync(
        Guid profileId, Guid messageId, int expectedRevision, CancellationToken ct)
    {
        var reply = await ExecuteAsync(profileId, messageId, expectedRevision, ct);
        return reply is null ? null : new JournalTextRecord(reply.Id, reply.ConversationId, reply.Revision,
            "assistant", reply.Text, reply.RecordedAt);
    }

    public async Task<JournalMessage?> ExecuteAsync(
        Guid profileId, Guid messageId, int expectedRevision, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (profileId == Guid.Empty || messageId == Guid.Empty || expectedRevision < 1)
        {
            throw new ArgumentException("Invalid journal turn identity or revision.");
        }
        var owner = await textRepository.FindMessageAsync(profileId, messageId, ct);
        if (owner is null || owner.ProfileId != profileId || owner.Id != messageId
            || owner.Speaker != JournalSpeaker.Owner || owner.Revision != expectedRevision)
        {
            return null;
        }

        var memoryEpoch = await journal.ReadMemoryEpochAsync(profileId, ct);
        var savedReply = await journal.FindCurrentReplyAsync(profileId, messageId, expectedRevision, ct);
        if (savedReply is not null)
        {
            return savedReply;
        }

        // Search bounds its query independently of the length permitted for a journal entry.
        var query = owner.Text.Length <= 1000 ? owner.Text : owner.Text[..1000].TrimEnd();
        if (query.Length > 0 && char.IsHighSurrogate(query[^1])) { query = query[..^1]; }
        IReadOnlyList<JournalSearchHit> memory = string.IsNullOrWhiteSpace(query)
            ? []
            : await journal.SearchMemoryAsync(profileId, query, ct: ct);
        var answer = await generator.GenerateAsync(new(owner.Text, memory), ct);
        ArgumentException.ThrowIfNullOrWhiteSpace(answer);
        var reply = new JournalMessage(profileId, Guid.NewGuid(), owner.ConversationId, Guid.NewGuid(),
            JournalSpeaker.Assistant, answer, clock.UtcNow.ToUniversalTime());
        return await journal.AppendReplyAsync(reply, owner.Id, expectedRevision, memory, memoryEpoch, ct);
    }
}
