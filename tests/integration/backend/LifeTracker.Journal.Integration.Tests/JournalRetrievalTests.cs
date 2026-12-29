using System.Text.Json;
using LifeTracker.Journal.Application;
using LifeTracker.Infrastructure.Shared;
using LifeTracker.Journal.Domain;
using LifeTracker.Journal.Infrastructure;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchIncludesPastConversationsAndExcludesOtherProfilesAndPeople(bool semanticSearch)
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
        await AddSearchRecord(otherProfile, past, "Гулял с Анной в другом профиле.", friend, episode);

        var encoder = new FixtureMemoryEncoder(new Dictionary<string, float[]>
        {
            ["гулял"] = [1, 0],
            ["Гулял с Анной у реки."] = [1, 0],
            ["Та же прогулка с Анной."] = [0, 1],
        });
        var search = semanticSearch ? new SqliteJournalRepository(store, encoder) : repository;
        var result = Assert.Single(await search.SearchMemoryAsync(profile, "гулял", friend, Ct));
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
    public async Task SemanticSearchRanksParaphrasesUsingOnlyEligibleEvidence()
    {
        const string query = "Чем я убрал щепку из руки?";
        const string relevantQuote = "Вытащил занозу пинцетом.";
        const string irrelevantQuote = "Вернулся с прогулки.";
        var relevant = await AddSearchRecord(profile, conversation, relevantQuote, null, Guid.NewGuid());
        await AddSearchRecord(profile, conversation, irrelevantQuote, null, Guid.NewGuid());
        await AddSearchRecord(profile, conversation, "Не проверено", null, Guid.NewGuid(), "pending");
        await AddSearchRecord(profile, conversation, "Устаревшая цитата", null, Guid.NewGuid(), "superseded");
        var encoder = new FixtureMemoryEncoder(new Dictionary<string, float[]>
        {
            [query] = [2, 0],
            [relevantQuote] = [3, 0],
            [irrelevantQuote] = [3, 4],
        });
        var semantic = new SqliteJournalRepository(store, encoder);

        var hits = await semantic.SearchMemoryAsync(profile, query, ct: Ct);

        Assert.Equal(2, hits.Count);
        Assert.Equal(relevant, hits[0].Candidate.Id);
        var repeated = await semantic.SearchMemoryAsync(profile, query, ct: Ct);
        Assert.Equal(hits, repeated);
        Assert.Single(encoder.Requests.SelectMany(batch => batch), text => text == relevantQuote);
        Assert.Single(encoder.Requests.SelectMany(batch => batch), text => text == irrelevantQuote);

        await Correct(Correction() with { MessageId = hits[0].Candidate.Evidence.MessageId });
        var afterCorrection = Assert.Single(await semantic.SearchMemoryAsync(profile, query, ct: Ct));
        Assert.Equal(irrelevantQuote, afterCorrection.Candidate.Evidence.Quote);
    }

    [Fact]
    public async Task SemanticSearchExcludesSourceCorrectedWhileEncoding()
    {
        const string query = "Что было на прогулке?";
        const string quote = "Гулял у реки.";
        await AddSearchRecord(profile, conversation, quote, null, Guid.NewGuid());
        var original = Assert.Single(await repository.SearchMemoryAsync(profile, "гулял", ct: Ct));
        var encoder = new CorrectingMemoryEncoder(async () =>
            await Correct(Correction() with { MessageId = original.Candidate.Evidence.MessageId }));
        var semantic = new SqliteJournalRepository(store, encoder);

        Assert.Empty(await semantic.SearchMemoryAsync(profile, query, ct: Ct));
        Assert.True(encoder.Corrected);
    }

    [Fact]
    public async Task SemanticSearchRebuildsVectorsFromRestoredAcceptedSources()
    {
        const string query = "Чем достал щепку?";
        const string quote = "Вытащил занозу пинцетом.";
        await AddSearchRecord(profile, conversation, quote, null, Guid.NewGuid());
        var vectors = new Dictionary<string, float[]> { [query] = [1, 0], [quote] = [1, 0] };
        var encoder = new FixtureMemoryEncoder(vectors);
        var semantic = new SqliteJournalRepository(store, encoder);
        var original = Assert.Single(await semantic.SearchMemoryAsync(profile, query, ct: Ct));
        await ProfileCredential.LoadOrCreateAsync(ProfileRoot, true, Ct);
        await store.DisposeAsync();
        var backup = Path.Combine(root, "semantic-backup");
        var restored = Path.Combine(root, "semantic-restored");
        await OfflineProfileBackup.CreateAsync(ProfileRoot, backup, Ct);
        store = await SqliteStore.OpenExistingAsync(ProfileRoot, Ct);
        repository = new(store);
        await Correct(Correction() with { MessageId = original.Candidate.Evidence.MessageId });
        await AddSearchRecord(profile, conversation, "Запись после резервной копии.", null, Guid.NewGuid());
        await store.DisposeAsync();
        await OfflineProfileBackup.RestoreAsync(backup, restored, Ct);
        store = await SqliteStore.OpenExistingAsync(restored, Ct);
        var restoredEncoder = new FixtureMemoryEncoder(vectors);
        var restoredSearch = new SqliteJournalRepository(store, restoredEncoder);

        var result = Assert.Single(await restoredSearch.SearchMemoryAsync(profile, query, ct: Ct));

        Assert.Equal(original, result);
        Assert.Single(restoredEncoder.Requests.SelectMany(batch => batch), text => text == quote);
    }

    [Fact]
    public async Task UnavailableSemanticEncoderDoesNotChangeAcceptedMemory()
    {
        await AddSearchRecord(profile, conversation, "Гулял у реки.", null, Guid.NewGuid());
        var original = Assert.Single(await repository.SearchMemoryAsync(profile, "гулял", ct: Ct));
        var semantic = new SqliteJournalRepository(store, new UnavailableMemoryEncoder());

        await Assert.ThrowsAsync<HttpRequestException>(() => semantic.SearchMemoryAsync(profile, "гулял", ct: Ct));

        var lexical = Assert.Single(await repository.SearchMemoryAsync(profile, "гулял", ct: Ct));
        Assert.Equal(original, lexical);
    }

    private sealed class UnavailableMemoryEncoder : IJournalMemoryEncoder
    {
        public Task<IReadOnlyList<float[]>> EncodeAsync(IReadOnlyList<string> texts, CancellationToken ct) =>
            Task.FromException<IReadOnlyList<float[]>>(new HttpRequestException("Synthetic encoder unavailable."));
    }

    private sealed class CorrectingMemoryEncoder(Func<Task> correct) : IJournalMemoryEncoder
    {
        public bool Corrected { get; private set; }

        public async Task<IReadOnlyList<float[]>> EncodeAsync(IReadOnlyList<string> texts, CancellationToken ct)
        {
            if (!Corrected)
            {
                await correct();
                Corrected = true;
            }
            return texts.Select(_ => new float[] { 1, 0 }).ToArray();
        }
    }

    [Fact]
    public async Task SemanticSearchEncodesLongQuotesInSmallerBatches()
    {
        const string query = "Что я записал?";
        var vectors = new Dictionary<string, float[]> { [query] = [1, 0] };
        for (var index = 0; index < 9; index++)
        {
            var quote = new string('а', 512) + index;
            await AddSearchRecord(profile, conversation, quote, null, Guid.NewGuid());
            vectors.Add(quote, [1, 0]);
        }

        var encoder = new FixtureMemoryEncoder(vectors);
        var semantic = new SqliteJournalRepository(store, encoder);

        await semantic.SearchMemoryAsync(profile, query, ct: Ct);

        Assert.Equal(new[] { 1, 8, 1 }, encoder.Requests.Select(batch => batch.Length));
    }

    private sealed class FixtureMemoryEncoder(IReadOnlyDictionary<string, float[]> vectors) : IJournalMemoryEncoder
    {
        public List<string[]> Requests { get; } = [];

        public Task<IReadOnlyList<float[]>> EncodeAsync(IReadOnlyList<string> texts, CancellationToken ct)
        {
            Requests.Add(texts.ToArray());
            return Task.FromResult<IReadOnlyList<float[]>>(texts.Select(text => vectors[text]).ToArray());
        }
    }

    [Fact]
    public async Task SearchRanksSpecificTermsAboveRepeatedNarration()
    {
        var relevant = await AddSearchRecord(profile, conversation, "Музей открыл новую выставку.", null, Guid.NewGuid());
        for (var index = 0; index < 9; index++)
        {
            await AddSearchRecord(profile, conversation, $"Сегодня я снова думал про расписание {index}.", null, Guid.NewGuid());
        }

        var hits = await repository.SearchMemoryAsync(profile, "Сегодня я снова думал про музей", ct: Ct);

        Assert.Equal(relevant, hits[0].Candidate.Id);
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
