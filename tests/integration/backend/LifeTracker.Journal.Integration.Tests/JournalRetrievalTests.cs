using LifeTracker.Journal.Domain;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests
{
    [Fact]
    public async Task SearchIncludesPastConversationsAndExcludesOtherProfilesAndPeople()
    {
        var friend = Guid.NewGuid();
        var colleague = Guid.NewGuid();
        var episode = Guid.NewGuid();
        var past = Guid.NewGuid();
        var otherProfile = Guid.NewGuid();
        await using var insert = store.Connection.CreateCommand();
        insert.CommandText = "INSERT INTO profiles(id,active) VALUES($id,0);";
        insert.Parameters.AddWithValue("$id", otherProfile.ToString("D"));
        await insert.ExecuteNonQueryAsync(Ct);

        await repository.SaveConversationAsync(new(profile, past, "Synthetic past conversation", Now), Ct);
        await repository.SaveConversationAsync(new(otherProfile, past, "Synthetic other profile", Now), Ct);
        await AddSearchRecord(profile, past, "Гулял с Анной у реки.", friend, episode);
        await AddSearchRecord(profile, conversation, "Та же прогулка с Анной.", friend, episode);
        await AddSearchRecord(profile, conversation, "Гулял с коллегой Анной.", colleague, Guid.NewGuid());
        await AddSearchRecord(otherProfile, past, "Гулял с Анной у реки.", friend, episode);

        var result = Assert.Single(await repository.SearchMemoryAsync(profile, "гулял", friend, Ct));
        Assert.Equal(past, result.Candidate.Evidence.ConversationId);
        Assert.Equal(profile, result.Candidate.Evidence.ProfileId);
        Assert.Equal(friend, result.Candidate.PersonId);
        Assert.Equal(episode, result.Candidate.EpisodeId);
    }

    [Fact]
    public async Task SearchExcludesPendingAndCorrectedEntries()
    {
        var accepted = Proposal();
        await repository.SaveProposalAsync(accepted, Ct);
        await Decide(Review(accepted));
        await repository.SaveProposalAsync(Proposal(), Ct);

        Assert.Equal(accepted.Id, Assert.Single(await repository.SearchMemoryAsync(profile, "walk", ct: Ct)).ExtractionId);
        await Correct(Correction());
        Assert.Empty(await repository.SearchMemoryAsync(profile, "walk", ct: Ct));
    }

    [Fact]
    public async Task SearchRanksTextMatchesAheadOfOtherRecordsForTheSamePerson()
    {
        var personId = Guid.NewGuid();
        for (var i = 0; i < 9; i++)
        {
            await AddSearchRecord(profile, conversation, $"Обсудили проект {i}.", personId, Guid.NewGuid());
        }
        await AddSearchRecord(profile, conversation, "Вернули книгу в библиотеку.", personId, Guid.NewGuid());

        var results = await repository.SearchMemoryAsync(profile, "книгу в библиотеку", personId, Ct);

        Assert.Equal(8, results.Count);
        Assert.Equal("Вернули книгу в библиотеку.", results[0].Candidate.Evidence.Quote);
    }

    private async Task AddSearchRecord(Guid profileId, Guid conversationId, string text, Guid personId, Guid episodeId)
    {
        var message = Guid.NewGuid();
        var source = Guid.NewGuid();
        await repository.AppendMessageAsync(new(profileId, message, conversationId, source, JournalSpeaker.Owner, text, Now), Ct);
        var evidence = new EvidenceSpan(profileId, conversationId, message, 1, text, 0, text.Length);
        var candidate = new ExtractionCandidate(Guid.NewGuid(), ExtractionKind.Event, text, ClaimSubject.OtherPerson,
            ClaimPolarity.Affirmed, evidence, ClaimModality.ReportedOccurrence, personId, episodeId);
        var proposal = ExtractionRevision.Propose(profileId, Guid.NewGuid(), conversationId, source,
            "synthetic-retrieval-model", [candidate], Now);
        await repository.SaveProposalAsync(proposal, Ct);
        await Decide(Review(proposal) with { ProfileId = profileId });
    }
}
