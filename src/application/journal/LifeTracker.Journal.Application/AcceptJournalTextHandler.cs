using System.Security.Cryptography;
using System.Text.Json;
using LifeTracker.Application.Abstractions;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;

namespace LifeTracker.Journal.Application;

public sealed record JournalTextCommit(AcceptJournalTextCommand Command, string Fingerprint,
    Conversation? NewConversation, JournalMessage Message);

/// <summary>Acceptance atomically stores the optional conversation, owner message and both source/command receipts.</summary>
public interface IJournalTextRepository
{
    Task<JournalTextReceipt?> FindTextReceiptAsync(Guid profileId, string key, string fingerprint, CancellationToken ct);
    Task<JournalTextReceipt> AcceptTextAsync(JournalTextCommit commit, CancellationToken ct);
    Task<JournalMessage?> FindMessageAsync(Guid profileId, Guid messageId, CancellationToken ct);
}

public static class JournalTextValidation
{
    public static void Validate(AcceptJournalTextCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.ProfileId == Guid.Empty || command.CommandId == Guid.Empty || command.ConversationId == Guid.Empty)
        {
            throw new ArgumentException("Invalid text command identity.", nameof(command));
        }
        if (string.IsNullOrWhiteSpace(command.IdempotencyKey) || command.IdempotencyKey.Length is < 8 or > 128
            || command.IdempotencyKey.Any(char.IsControl))
        {
            throw new ArgumentException("Invalid idempotency key.", nameof(command));
        }
        JournalMessage.ValidateText(command.Text);
    }
    public static string Fingerprint(AcceptJournalTextCommand command)
    {
        Validate(command);
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { Operation = "journal-text-v1", command.ProfileId, command.ConversationId, command.Text })));
    }
}

public sealed class AcceptJournalTextHandler(IJournalTextRepository repository, IUtcClock clock) : IAcceptJournalText
{
    public async Task<JournalTextReceipt> ExecuteAsync(AcceptJournalTextCommand command, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var fingerprint = JournalTextValidation.Fingerprint(command);
        var receipt = await repository.FindTextReceiptAsync(command.ProfileId, command.IdempotencyKey, fingerprint, ct);
        if (receipt is not null) { return receipt; }
        var now = clock.UtcNow.ToUniversalTime();
        var conversationId = command.ConversationId ?? Guid.NewGuid();
        var conversation = command.ConversationId is null ? new Conversation(command.ProfileId, conversationId, "Запись дневника", now) : null;
        var message = new JournalMessage(command.ProfileId, Guid.NewGuid(), conversationId, Guid.NewGuid(), JournalSpeaker.Owner, command.Text, now);
        return await repository.AcceptTextAsync(new(command, fingerprint, conversation, message), ct);
    }
}

public sealed class GetJournalMessageQuery(IJournalTextRepository repository) : IGetJournalMessage
{
    public async Task<JournalTextRecord> ExecuteAsync(Guid profileId, Guid messageId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (profileId == Guid.Empty || messageId == Guid.Empty) { throw new ArgumentException("Invalid message identity."); }
        var message = await repository.FindMessageAsync(profileId, messageId, ct) ?? throw new JournalMessageNotFoundException();
        if (message.ProfileId != profileId || message.Id != messageId) { throw new InvalidOperationException("Repository returned a message outside scope."); }
        return new(message.Id, message.ConversationId, message.Revision,
            message.Speaker == JournalSpeaker.Owner ? "owner" : "assistant", message.Text, message.RecordedAt);
    }
}
