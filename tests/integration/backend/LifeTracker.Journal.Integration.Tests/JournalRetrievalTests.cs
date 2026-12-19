using System.Text.Json;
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

    [Fact]
    public async Task SearchMeetsDevelopmentRecallAndExcludesForbiddenRecords()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "journal-retrieval-development.json");
        await using var stream = File.OpenRead(path);
        var fixture = (await JsonSerializer.DeserializeAsync<RetrievalFixture>(
            stream, new JsonSerializerOptions(JsonSerializerDefaults.Web), Ct))!;

        var other = Guid.NewGuid();
        await using var insert = store.Connection.CreateCommand();
        insert.CommandText = "INSERT INTO profiles(id,active) VALUES($id,0);";
        insert.Parameters.AddWithValue("$id", other.ToString("D"));
        await insert.ExecuteNonQueryAsync(Ct);

        var profiles = new Dictionary<string, Guid> { [fixture.Profile] = profile, ["other"] = other };
        var people = fixture.Entries.Select(entry => entry.Person).OfType<string>().Distinct()
            .ToDictionary(person => person, _ => Guid.NewGuid());
        var episodes = fixture.Entries.Select(entry => entry.Episode).Distinct()
            .ToDictionary(episode => episode, _ => Guid.NewGuid());
        var conversations = new Dictionary<(Guid ProfileId, string Name), Guid>();
        var ids = new Dictionary<string, Guid>();
        foreach (var entry in fixture.Entries)
        {
            var profileId = profiles[entry.Profile];
            var key = (profileId, entry.Conversation);
            if (!conversations.TryGetValue(key, out var conversationId))
            {
                conversationId = Guid.NewGuid();
                conversations.Add(key, conversationId);
                await repository.SaveConversationAsync(new(profileId, conversationId, entry.Conversation, Now), Ct);
            }
            ids.Add(entry.Id, await AddSearchRecord(profileId, conversationId, entry.Text,
                entry.Person is { } person ? people[person] : null, episodes[entry.Episode], entry.Status));
        }

        var forbidden = fixture.Forbidden.Select(id => ids[id]).ToHashSet();
        var recalls = new List<double>();
        foreach (var query in fixture.Queries)
        {
            var results = await repository.SearchMemoryAsync(profile, query.Text,
                query.Person is { } person ? people[person] : null, Ct);
            var returned = results.Select(hit => hit.Candidate.Id).ToHashSet();
            Assert.InRange(results.Count, 0, 8);
            Assert.Empty(returned.Intersect(forbidden));
            if (query.Expected.Length > 0)
            {
                recalls.Add((double)query.Expected.Count(id => returned.Contains(ids[id])) / query.Expected.Length);
            }
        }
        Assert.True(recalls.Average() >= 0.90, $"Development recall@8: {recalls.Average():P0}");
    }

    private sealed record RetrievalFixture(string Profile, RetrievalEntry[] Entries, RetrievalQuery[] Queries, string[] Forbidden);
    private sealed record RetrievalEntry(string Id, string Episode, string Profile, string Conversation, string Status, string? Person, string Text);
    private sealed record RetrievalQuery(string Text, string? Person, string[] Expected);

    private async Task<Guid> AddSearchRecord(Guid profileId, Guid conversationId, string text, Guid? personId, Guid episodeId, string status = "accepted")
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
        if (status != "pending")
        {
            await Decide(Review(proposal) with { ProfileId = profileId });
        }
        if (status == "superseded")
        {
            await Correct(Correction() with { ProfileId = profileId, MessageId = message });
        }
        return candidate.Id;
    }
}
