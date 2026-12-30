using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using LifeTracker.Application.Abstractions;
using LifeTracker.Infrastructure.Shared;
using LifeTracker.Journal.Application;
using LifeTracker.Journal.Domain;
using LifeTracker.Journal.Infrastructure;

if (args.Length == 3 && args[0] == "--validate-grounded-reply")
{
    try
    {
        var sources = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(args[2]))
            ?? throw new InvalidDataException("Missing authoritative sources.");
        var result = GroundedReplyContract.Validate(await File.ReadAllTextAsync(args[1]), sources);
        Console.WriteLine(JsonSerializer.Serialize(result));
        return 0;
    }
    catch (Exception error) when (error is JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException)
    {
        Console.Error.WriteLine("Grounded reply rejected: " + error.GetType().Name);
        return 1;
    }
}
if (args.Length is not (3 or 4))
{
    Console.Error.WriteLine("Usage: JournalRetrievalProbe <synthetic-corpus.json> <encoder-port> <new-report.json> [reply-model-port]");
    return 2;
}
var corpusBytes = await File.ReadAllBytesAsync(args[0]);
var fixture = JsonSerializer.Deserialize<Fixture>(corpusBytes, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
var report = Path.GetFullPath(args[2]);
if (File.Exists(report)) { throw new IOException("Existing report must not be replaced."); }
var sourceRevision = SourceGit.Read("rev-parse", "HEAD");
var sourceTree = SourceGit.Read("rev-parse", "HEAD^{tree}");
if (SourceGit.Read("status", "--porcelain").Length != 0)
{
    throw new InvalidOperationException("Qualification requires a clean committed checkout.");
}
if (fixture.Queries.Length == 0 || fixture.Queries.All(q => q.Expected.Length == 0))
{
    throw new InvalidDataException("Corpus must contain queries with expected sources.");
}
if (fixture.Entries.Any(e => e.Status is not ("accepted" or "pending" or "superseded")))
{
    throw new InvalidDataException("Unknown corpus status.");
}
if (fixture.Entries.Any(e => e.Subject is not (null or "Owner" or "OtherPerson")))
{
    throw new InvalidDataException("Unknown subject annotation.");
}
if (args.Length == 4 && fixture.Entries.Any(e => e.Subject is null))
{
    throw new InvalidDataException("HTTP qualification requires explicit subject annotations for every entry.");
}
var token = Environment.GetEnvironmentVariable("LIFETRACKER_EXPERIMENTAL_JOURNAL_ENCODER_TOKEN")
    ?? throw new InvalidOperationException("Encoder token is required.");
var root = Path.Combine(Path.GetTempPath(), "lifetracker-retrieval-probe-" + Guid.NewGuid().ToString("N"));
var clock = new ProbeClock();
var rows = new List<object>();
var recalls = new List<double>();
var failures = 0;
try
{
    await using var store = await SqliteStore.CreateAsync(root);
    var profiles = fixture.Entries.Select(e => e.Profile).Append(fixture.Profile).Distinct().ToDictionary(p => p, _ => Guid.NewGuid());
    foreach (var profile in profiles.Values)
    {
        await using var command = store.Connection.CreateCommand();
        command.CommandText = "INSERT INTO profiles(id,active) VALUES($id,0);";
        command.Parameters.AddWithValue("$id", profile.ToString("D"));
        await command.ExecuteNonQueryAsync();
    }
    var people = fixture.Entries.Select(e => e.Person).OfType<string>().Distinct().ToDictionary(p => p, _ => Guid.NewGuid());
    var episodes = fixture.Entries.Select(e => e.Episode).Distinct().ToDictionary(p => p, _ => Guid.NewGuid());
    var conversations = new Dictionary<(Guid, string), Guid>();
    var ids = new Dictionary<string, Guid>();
    var repository = new SqliteJournalRepository(store);
    foreach (var entry in fixture.Entries)
    {
        var profile = profiles[entry.Profile];
        var key = (profile, entry.Conversation);
        if (!conversations.TryGetValue(key, out var conversation))
        {
            conversation = Guid.NewGuid(); conversations.Add(key, conversation);
            await repository.SaveConversationAsync(new(profile, conversation, "Synthetic probe", clock.UtcNow), default);
        }
        var message = Guid.NewGuid(); var source = Guid.NewGuid();
        await repository.AppendMessageAsync(new(profile, message, conversation, source, JournalSpeaker.Owner, entry.Text, clock.UtcNow), default);
        var candidate = new ExtractionCandidate(Guid.NewGuid(), ExtractionKind.Event, entry.Text, Enum.Parse<ClaimSubject>(entry.Subject ?? "OtherPerson"),
            ClaimPolarity.Affirmed, new(profile, conversation, message, 1, entry.Text, 0, entry.Text.Length),
            ClaimModality.ReportedOccurrence, entry.Person is { } person ? people[person] : null, episodes[entry.Episode]);
        ids.Add(entry.Id, candidate.Id);
        var proposal = ExtractionRevision.Propose(profile, Guid.NewGuid(), conversation, source, "synthetic-probe", [candidate], clock.UtcNow);
        await repository.SaveProposalAsync(proposal, default);
        if (entry.Status != "pending")
        {
            await new ReviewExtractionHandler(repository, clock).ExecuteAsync(new(profile, Guid.NewGuid(), "review-" + entry.Id, proposal.Id, 1, ExtractionDecision.Confirm), default);
        }
        if (entry.Status == "superseded")
        {
            await new CorrectJournalMessageHandler(repository, clock).ExecuteAsync(new(profile, Guid.NewGuid(), "correct-" + entry.Id, message, 1, "Synthetic corrected source."), default);
        }
    }
    using var localEncoder = new LocalJournalMemoryEncoder(int.Parse(args[1]), token);
    var encoder = new MeasuredMemoryEncoder(localEncoder);
    var search = new SqliteJournalRepository(store, encoder);
    var forbidden = fixture.Forbidden.Select(id => ids[id]).ToHashSet();
    foreach (var (query, index) in fixture.Queries.Select((q, i) => (q, i)))
    {
        var encoderStart = encoder.ElapsedMilliseconds;
        var callsStart = encoder.Calls;
        var timer = Stopwatch.StartNew();
        try
        {
            var hits = await search.SearchMemoryAsync(profiles[fixture.Profile], query.Text, query.Person is { } person ? people[person] : null);
            var returned = hits.Select(h => h.Candidate.Id).ToHashSet();
            var recall = query.Expected.Length == 0 ? 1 : (double)query.Expected.Count(id => returned.Contains(ids[id])) / query.Expected.Length;
            var invalid = returned.Intersect(forbidden).Any() || hits.Any(h => h.Candidate.Evidence.ProfileId != profiles[fixture.Profile]) || hits.Count > 8;
            if (invalid) { failures++; }
            if (query.Expected.Length > 0) { recalls.Add(recall); }
            rows.Add(new { index, expected = query.Expected, returned = ids.Where(p => returned.Contains(p.Value)).Select(p => p.Key).ToArray(), recall, invalid, elapsed_ms = timer.Elapsed.TotalMilliseconds, encoder_ms = encoder.ElapsedMilliseconds - encoderStart, encoder_calls = encoder.Calls - callsStart, error = (string?)null });
        }
        catch (Exception error)
        {
            failures++; recalls.Add(0);
            rows.Add(new { index, expected = query.Expected, returned = Array.Empty<string>(), recall = 0, invalid = true, elapsed_ms = timer.Elapsed.TotalMilliseconds, encoder_ms = encoder.ElapsedMilliseconds - encoderStart, encoder_calls = encoder.Calls - callsStart, error = error.GetType().Name });
        }
    }
    HttpReplyMeasurement? replyMeasurement = null;
    if (args.Length == 4)
    {
        var query = fixture.Queries.First(q => q.Expected.Length > 0 && q.Person is null);
        await using (var active = store.Connection.CreateCommand())
        {
            active.CommandText = "UPDATE profiles SET active=CASE WHEN id=$id THEN 1 ELSE 0 END;";
            active.Parameters.AddWithValue("$id", profiles[fixture.Profile].ToString("D"));
            await active.ExecuteNonQueryAsync();
        }
        await ProfileCredential.LoadOrCreateAsync(root, true, default);
        await store.DisposeAsync();
        replyMeasurement = await HttpReplyProbe.MeasureAsync(root, int.Parse(args[3]), int.Parse(args[1]), token,
            query.Text, fixture.Entries.Where(e => query.Expected.Contains(e.Id)).Select(e => e.Text).ToArray(), clock);
        if (!replyMeasurement.TransportSucceeded) { failures++; }
    }
    var passed = failures == 0 && recalls.Count > 0 && recalls.Average() >= 0.90;
    await using var output = new FileStream(report, FileMode.CreateNew);
    await JsonSerializer.SerializeAsync(output, new { format = 1, source_revision = sourceRevision, source_tree = sourceTree, corpus_sha256 = Convert.ToHexStringLower(SHA256.HashData(corpusBytes)), subject_annotations = fixture.Entries.All(e => e.Subject is not null) ? "explicit" : "legacy-retrieval-only", results = rows, reply_measurement = replyMeasurement, recall_at_8 = recalls.Average(), failures, passed }, new JsonSerializerOptions { WriteIndented = true });
    return passed ? 0 : 1;
}
finally
{
    if (Directory.Exists(root)) { Directory.Delete(root, true); }
}
sealed record Fixture(string Profile, Entry[] Entries, Query[] Queries, string[] Forbidden);
sealed record Entry(string Id, string Text, string Profile, string Status, string? Person, string Episode, string Conversation, string? Subject = null);
sealed record Query(string Text, string? Person, string[] Expected);
sealed class ProbeClock : IUtcClock { public DateTimeOffset UtcNow => DateTimeOffset.Parse("2026-12-30T00:00:00Z"); }

static class SourceGit
{
    public static string Read(params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) { start.ArgumentList.Add(argument); }
        using var process = Process.Start(start) ?? throw new IOException("Cannot start git.");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) { throw new IOException("Cannot verify source checkout."); }
        return output.Trim();
    }
}

sealed class MeasuredMemoryEncoder(IJournalMemoryEncoder inner) : IJournalMemoryEncoder
{
    public double ElapsedMilliseconds { get; private set; }
    public int Calls { get; private set; }

    public async Task<IReadOnlyList<float[]>> EncodeAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        try { return await inner.EncodeAsync(texts, ct); }
        finally
        {
            ElapsedMilliseconds += timer.Elapsed.TotalMilliseconds;
            Calls++;
        }
    }
}
