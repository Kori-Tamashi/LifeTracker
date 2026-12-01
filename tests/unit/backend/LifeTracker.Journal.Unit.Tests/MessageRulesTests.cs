using LifeTracker.Journal.Domain;
using LifeTracker.Testing;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed class MessageRulesTests
{
    private static JournalMessage Message(JournalSpeaker speaker = JournalSpeaker.Owner) => new(JournalSamples.Profile,
        JournalSamples.Message, JournalSamples.ConversationId, Guid.NewGuid(), speaker, "Original source", JournalSamples.Now);

    [Fact]
    public void CorrectionAppendsRevisionAndPreservesOriginalSourceIdentityAndTime()
    {
        var original = Message();
        var revised = original.CorrectText(1, "Corrected source");
        Assert.Equal(2, revised.Revision);
        Assert.Equal(original.Id, revised.Id);
        Assert.Equal(original.SourceEventId, revised.SourceEventId);
        Assert.Equal(original.RecordedAt, revised.RecordedAt);
        Assert.Equal("Original source", original.Text);
        Assert.Equal(1, original.Revision);
    }

    [Fact]
    public void AssistantStaleOrUnchangedMessagesCannotBeCorrected()
    {
        Assert.Throws<InvalidOperationException>(() => Message(JournalSpeaker.Assistant).CorrectText(1, "Correction"));
        Assert.Throws<InvalidOperationException>(() => Message().CorrectText(2, "Correction"));
        Assert.Throws<ArgumentException>(() => Message().CorrectText(1, "Original source"));
    }

    [Fact]
    public void TextLimitCountsUnicodeScalarsAndRejectsIncompleteSurrogates()
    {
        JournalMessage.ValidateText(string.Concat(Enumerable.Repeat("😀", 20000)));
        Assert.Throws<ArgumentException>(() => JournalMessage.ValidateText(new string('x', 20001)));
        Assert.Throws<ArgumentException>(() => JournalMessage.ValidateText("\uD800"));
        Assert.Throws<ArgumentOutOfRangeException>(() => JournalMessage.Rehydrate(JournalSamples.Profile, JournalSamples.Message,
            JournalSamples.ConversationId, Guid.NewGuid(), JournalSpeaker.Owner, "Synthetic source", JournalSamples.Now, 0));
    }
}
