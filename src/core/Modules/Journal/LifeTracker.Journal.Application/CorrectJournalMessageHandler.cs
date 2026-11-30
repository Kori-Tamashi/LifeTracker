using System.Security.Cryptography;
using System.Text.Json;
using LifeTracker.Application.Abstractions;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Domain;

namespace LifeTracker.Journal.Application;

public sealed record CorrectJournalMessageCommand(Guid ProfileId, Guid CommandId, string IdempotencyKey,
    Guid MessageId, int ExpectedRevision, string Text)
{
    public void Validate()
    {
        if (ProfileId == Guid.Empty || CommandId == Guid.Empty || MessageId == Guid.Empty || ExpectedRevision < 1)
        {
            throw new ArgumentException("Invalid correction identity or revision.");
        }
        if (string.IsNullOrWhiteSpace(IdempotencyKey) || IdempotencyKey.Length is < 8 or > 128 || IdempotencyKey.Any(char.IsControl))
        {
            throw new ArgumentException("Invalid idempotency key.");
        }
        JournalMessage.ValidateText(Text);
    }

    public string Fingerprint()
    {
        Validate();
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { Operation = "journal-correct-v1", ProfileId, MessageId, ExpectedRevision, Text })));
    }
}

public sealed record MessageCorrectionReceipt(Guid CommandId, Guid MessageId, int Revision,
    IReadOnlyList<Guid> InvalidatedExtractionIds);

/// <summary>Atomically compare/append message revision, invalidate dependent extractions and persist a replay receipt.</summary>
public interface IJournalMessageCorrectionRepository
{
    Task<MessageCorrectionReceipt> CorrectMessageAsync(CorrectJournalMessageCommand command, DateTimeOffset at, CancellationToken ct);
}

public sealed class CorrectJournalMessageHandler(IJournalMessageCorrectionRepository repository, IUtcClock clock) : ICorrectJournalText
{
    async Task<JournalTextCorrectionReceipt> ICorrectJournalText.ExecuteAsync(CorrectJournalTextCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        try
        {
            var result = await ExecuteAsync(new(command.ProfileId, command.CommandId, command.IdempotencyKey,
                command.MessageId, command.ExpectedRevision, command.Text), ct);
            return new(result.CommandId, result.MessageId, result.Revision);
        }
        catch (KeyNotFoundException) { throw new JournalMessageNotFoundException(); }
    }

    public Task<MessageCorrectionReceipt> ExecuteAsync(CorrectJournalMessageCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        ct.ThrowIfCancellationRequested();
        command.Validate();
        return repository.CorrectMessageAsync(command, clock.UtcNow, ct);
    }
}
