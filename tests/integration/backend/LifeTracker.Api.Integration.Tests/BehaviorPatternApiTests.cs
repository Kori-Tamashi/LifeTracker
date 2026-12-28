using System.Globalization;
using System.Net;
using System.Text.Json;
using Xunit;

namespace LifeTracker.Host.Tests;

public sealed partial class ApiFlowTests
{
    private async Task<Guid> BehaviorSourceAsync(string text)
    {
        using var response = await RequestAsync(HttpMethod.Post, "messages", JsonSerializer.Serialize(new { text }),
            "synthetic-behavior-source-" + Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("resource_id").GetGuid();
    }

    private string BehaviorBody(Guid message, string quote, Guid? pattern = null, int? expected = null,
        Guid? extraction = null, Guid? episode = null, int messageRevision = 1) => JsonSerializer.Serialize(new
        {
            pattern_id = pattern,
            expected_pattern_revision = expected,
            title = pattern is null ? "Синтетические прогулки" : null,
            message_id = message,
            expected_message_revision = messageRevision,
            extraction_id = extraction,
            description = "Синтетическая прогулка",
            quote,
            occurred_on = clock.UtcNow.ToOffset(TimeSpan.FromHours(3)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            episode_id = episode,
            occurred = true,
            contradicts = false
        });

    [Fact]
    public async Task OwnerObservationPersistsAcrossRestartWithLiteralSourceAndReplay()
    {
        const string text = "Синтетическая запись: я погулял.";
        var message = await BehaviorSourceAsync(text);
        var body = BehaviorBody(message, "я погулял");
        using var response = await RequestAsync(HttpMethod.Post, "behavior-patterns/evidence", body, "synthetic-pattern-first");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var receipt = await JsonAsync(response);
        var pattern = receipt.GetProperty("resource_id").GetGuid();
        Assert.Equal("/api/v1/behavior-patterns/" + pattern, response.Headers.Location!.OriginalString);
        await RestartAsync();
        using var replay = await RequestAsync(HttpMethod.Post, "behavior-patterns/evidence", body, "synthetic-pattern-first");
        Assert.Equal(receipt.GetRawText(), (await JsonAsync(replay)).GetRawText());
        using var read = await client.GetAsync("behavior-patterns/" + pattern, Ct);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var record = await JsonAsync(read);
        Assert.Equal("insufficient_evidence", record.GetProperty("assessment").GetProperty("status").GetString());
        Assert.Equal(1, record.GetProperty("assessment").GetProperty("independent_episodes").GetInt32());
        var source = Assert.Single(record.GetProperty("evidence").EnumerateArray());
        Assert.Equal(message, source.GetProperty("message_id").GetGuid());
        Assert.Equal("я погулял", source.GetProperty("quote").GetString());
        using var list = await client.GetAsync("behavior-patterns", Ct);
        Assert.Single((await JsonAsync(list)).EnumerateArray());
        using var mismatch = await RequestAsync(HttpMethod.Post, "behavior-patterns/evidence", BehaviorBody(message, text), "synthetic-pattern-first");
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
    }

    [Fact]
    public async Task CorrectedDiarySourceIsExcludedUntilItsCurrentRevisionIsConfirmed()
    {
        var message = await BehaviorSourceAsync("Синтетическая прогулка утром.");
        using var initial = await RequestAsync(HttpMethod.Post, "behavior-patterns/evidence",
            BehaviorBody(message, "прогулка утром"), "synthetic-pattern-create");
        var pattern = (await JsonAsync(initial)).GetProperty("resource_id").GetGuid();
        using var previous = await client.GetAsync("behavior-patterns/" + pattern, Ct);
        var evidence = Assert.Single((await JsonAsync(previous)).GetProperty("evidence").EnumerateArray());
        using var correction = await RequestAsync(HttpMethod.Patch, "messages/" + message,
            JsonSerializer.Serialize(new { expected_revision = 1, text = "Синтетическая прогулка вечером." }), "synthetic-source-correction");
        Assert.Equal(HttpStatusCode.OK, correction.StatusCode);
        using var stale = await client.GetAsync("behavior-patterns/" + pattern, Ct);
        var staleRecord = await JsonAsync(stale);
        Assert.True(Assert.Single(staleRecord.GetProperty("evidence").EnumerateArray()).GetProperty("is_stale").GetBoolean());
        Assert.Equal(0, staleRecord.GetProperty("assessment").GetProperty("independent_episodes").GetInt32());
        var body = BehaviorBody(message, "прогулка вечером", pattern, 1,
            evidence.GetProperty("extraction_id").GetGuid(), evidence.GetProperty("episode_id").GetGuid(), 2);
        using var confirm = await RequestAsync(HttpMethod.Post, "behavior-patterns/evidence", body, "synthetic-reconfirm-evidence");
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        using var current = await client.GetAsync("behavior-patterns/" + pattern, Ct);
        var record = await JsonAsync(current);
        Assert.Equal(2, record.GetProperty("revision").GetInt32());
        Assert.Equal(1, record.GetProperty("assessment").GetProperty("independent_episodes").GetInt32());
        Assert.False(Assert.Single(record.GetProperty("evidence").EnumerateArray()).GetProperty("is_stale").GetBoolean());
        using var outdated = await RequestAsync(HttpMethod.Post, "behavior-patterns/evidence", body, "synthetic-outdated-pattern");
        Assert.Equal(HttpStatusCode.Conflict, outdated.StatusCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"message_id\":\"bad\"}")]
    [InlineData("{\"profile_id\":\"11111111-1111-1111-1111-111111111111\"}")]
    public async Task InvalidObservationPayloadDoesNotReserveTheCommand(string body)
    {
        using var refused = await RequestAsync(HttpMethod.Post, "behavior-patterns/evidence", body);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var message = await BehaviorSourceAsync("Синтетическая цитата для нового наблюдения.");
        using var valid = await RequestAsync(HttpMethod.Post, "behavior-patterns/evidence", BehaviorBody(message, "Синтетическая цитата"));
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }

    [Theory]
    [InlineData("behavior-patterns?profile_id=other", 400)]
    [InlineData("behavior-patterns/not-a-guid", 400)]
    [InlineData("behavior-patterns/11111111-1111-1111-1111-111111111111", 404)]
    public async Task InvalidObservationReadIsExplicitlyRefused(string path, int status)
    {
        using var response = await client.GetAsync(path, Ct);
        Assert.Equal(status, (int)response.StatusCode);
        Assert.DoesNotContain(root, (await JsonAsync(response)).GetRawText());
    }
}
