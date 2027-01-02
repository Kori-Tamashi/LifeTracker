using LifeTracker.Journal.Domain;
using LifeTracker.Journal.Infrastructure;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchPreservesWholeOwnerSourceSeparatelyFromReportedSubject(bool semanticSearch)
    {
        const string quote = "закончила задачу";
        var text = "Анна сказала, что " + quote + ". " + new string('я', 600) + ". Я не проверял её слова.";
        var messageId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var personId = Guid.NewGuid();
        var episodeId = Guid.NewGuid();
        await repository.AppendMessageAsync(new(profile, messageId, conversation, eventId,
            JournalSpeaker.Owner, text, Now), Ct);
        var evidence = new EvidenceSpan(profile, conversation, messageId, 1,
            text, text.IndexOf(quote, StringComparison.Ordinal), quote.Length);
        var candidate = new ExtractionCandidate(Guid.NewGuid(), ExtractionKind.Event, quote,
            ClaimSubject.OtherPerson, ClaimPolarity.Affirmed, evidence,
            ClaimModality.ReportedOccurrence, personId, episodeId);
        var proposal = ExtractionRevision.Propose(profile, Guid.NewGuid(), conversation, eventId,
            "synthetic-source-snapshot", [candidate], Now);
        await repository.SaveProposalAsync(proposal, Ct);
        await Decide(Review(proposal));
        var encoder = new FixtureMemoryEncoder(new Dictionary<string, float[]>
        {
            ["задачу"] = [1, 0],
            [quote] = [1, 0],
        });
        var search = semanticSearch ? new SqliteJournalRepository(store, encoder) : repository;

        var hit = Assert.Single(await search.SearchMemoryAsync(profile, "задачу", personId, Ct));

        var source = Assert.IsType<JournalMessage>(hit.Source);
        Assert.Equal(profile, source.ProfileId);
        Assert.Equal(conversation, source.ConversationId);
        Assert.Equal(messageId, source.Id);
        Assert.Equal(1, source.Revision);
        Assert.Equal(JournalSpeaker.Owner, source.Speaker);
        Assert.Equal(text, source.Text);
        Assert.Equal(quote, source.Text.Substring(hit.Candidate.Evidence.Start, hit.Candidate.Evidence.Length));
        Assert.Equal(ClaimSubject.OtherPerson, hit.Candidate.Subject);
        Assert.Equal(personId, hit.Candidate.PersonId);
        Assert.Equal(episodeId, hit.Candidate.EpisodeId);

        await Correct(Correction("Другой синтетический текст.") with { MessageId = messageId });

        Assert.Empty(await search.SearchMemoryAsync(profile, "задачу", personId, Ct));
        Assert.Equal(text, source.Text);
        Assert.Equal(1, source.Revision);
    }
}
