using LifeTracker.Kernel;

namespace LifeTracker.Journal.Domain;

public enum JournalSpeaker { Owner, Assistant }

public sealed record Conversation
{
    public Guid ProfileId { get; }
    public Guid Id { get; }
    public string Title { get; }
    public DateTimeOffset OpenedAt { get; }
    public Conversation(Guid profileId, Guid id, string title, DateTimeOffset openedAt)
    {
        ProfileId = Identifiers.RequireNonEmpty(profileId, nameof(profileId));
        Id = Identifiers.RequireNonEmpty(id, nameof(id));
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        Title = title;
        OpenedAt = openedAt.ToUniversalTime();
    }
}

public sealed record JournalMessage
{
    public Guid ProfileId { get; }
    public Guid Id { get; }
    public Guid ConversationId { get; }
    public Guid SourceEventId { get; }
    public JournalSpeaker Speaker { get; }
    public string Text { get; }
    public int Revision { get; }
    public DateTimeOffset RecordedAt { get; }
    public JournalMessage(Guid profileId, Guid id, Guid conversationId, Guid sourceEventId,
        JournalSpeaker speaker, string text, DateTimeOffset recordedAt)
        : this(profileId, id, conversationId, sourceEventId, speaker, text, recordedAt, 1) { }

    private JournalMessage(Guid profileId, Guid id, Guid conversationId, Guid sourceEventId,
        JournalSpeaker speaker, string text, DateTimeOffset recordedAt, int revision)
    {
        if (revision < 1) { throw new ArgumentOutOfRangeException(nameof(revision)); }
        Revision = revision;
        ProfileId = Identifiers.RequireNonEmpty(profileId, nameof(profileId));
        Id = Identifiers.RequireNonEmpty(id, nameof(id));
        ConversationId = Identifiers.RequireNonEmpty(conversationId, nameof(conversationId));
        SourceEventId = Identifiers.RequireNonEmpty(sourceEventId, nameof(sourceEventId));
        if (!Enum.IsDefined(speaker)) { throw new ArgumentOutOfRangeException(nameof(speaker)); }
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        Speaker = speaker;
        Text = text;
        RecordedAt = recordedAt.ToUniversalTime();
    }

    public static JournalMessage Rehydrate(Guid profileId, Guid id, Guid conversationId, Guid sourceEventId,
        JournalSpeaker speaker, string text, DateTimeOffset recordedAt, int revision) =>
        new(profileId, id, conversationId, sourceEventId, speaker, text, recordedAt, revision);

    public JournalMessage CorrectText(int expectedRevision, string text)
    {
        if (Speaker != JournalSpeaker.Owner || Revision != expectedRevision)
        {
            throw new InvalidOperationException("Only the current owner message may be corrected.");
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (Text == text) { throw new ArgumentException("Correction must change the source text.", nameof(text)); }
        return new(ProfileId, Id, ConversationId, SourceEventId, Speaker, text, RecordedAt, checked(Revision + 1));
    }
}
