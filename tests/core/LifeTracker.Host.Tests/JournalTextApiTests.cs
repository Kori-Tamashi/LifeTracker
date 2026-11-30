using System.Net;
using System.Text.Json;
using Xunit;

namespace LifeTracker.Host.Tests;

public sealed partial class ApiFlowTests
{
    [Fact]
    public async Task TextAcceptanceRestartReplayAndConversationContinuationPreserveSource()
    {
        const string original = "Синтетическая запись: сегодня я не гулял.\n  Пробелы сохраняются. ";
        var body = JsonSerializer.Serialize(new { text = original });
        using var created = await RequestAsync(HttpMethod.Post, "messages", body);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var receipt = await JsonAsync(created);
        Assert.Equal("completed", receipt.GetProperty("status").GetString());
        Assert.False(receipt.TryGetProperty("job_id", out _));
        var id = receipt.GetProperty("resource_id").GetString();
        using var read = await client.GetAsync("messages/" + id, Ct);
        var record = await JsonAsync(read);
        Assert.Equal(original, record.GetProperty("text").GetString());
        Assert.Equal("owner", record.GetProperty("role").GetString());
        var conversation = record.GetProperty("conversation_id").GetString();
        clock.UtcNow += TimeSpan.FromHours(2);
        await RestartAsync();
        using var replay = await RequestAsync(HttpMethod.Post, "messages", body);
        Assert.Equal(receipt.GetRawText(), (await JsonAsync(replay)).GetRawText());
        using var continued = await RequestAsync(HttpMethod.Post, "messages", JsonSerializer.Serialize(new
        {
            conversation_id = conversation,
            text = "Ещё одна синтетическая запись."
        }), "synthetic-second-message");
        Assert.Equal(HttpStatusCode.OK, continued.StatusCode);
        using var second = await client.GetAsync("messages/" + (await JsonAsync(continued)).GetProperty("resource_id").GetString(), Ct);
        Assert.Equal(conversation, (await JsonAsync(second)).GetProperty("conversation_id").GetString());
        using var conflict = await RequestAsync(HttpMethod.Post, "messages", JsonSerializer.Serialize(new { text = "Другой текст." }));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    [Theory]
    [InlineData("{}", 422)]
    [InlineData("{\"text\":\" \"}", 422)]
    [InlineData("{\"text\":null}", 400)]
    [InlineData("{\"text\":123}", 400)]
    [InlineData("{\"text\":\"synthetic\",\"role\":\"assistant\"}", 400)]
    [InlineData("{\"text\":\"synthetic\",\"profile_id\":\"other\"}", 400)]
    [InlineData("{\"text\":\"one\",\"text\":\"two\"}", 400)]
    [InlineData("{\"text\":\"synthetic\",\"conversation_id\":null}", 400)]
    [InlineData("{\"text\":\"synthetic\",\"conversation_id\":\"00000000-0000-0000-0000-000000000000\"}", 422)]
    [InlineData("{\"text\":\"synthetic\",\"media_id\":\"11111111-1111-1111-1111-111111111111\"}", 422)]
    [InlineData("{\"media_id\":\"11111111-1111-1111-1111-111111111111\"}", 503)]
    public async Task InvalidOrUnavailableMessageInputDoesNotAcknowledgeStorage(string body, int expected)
    {
        using var response = await RequestAsync(HttpMethod.Post, "messages", body);
        Assert.Equal(expected, (int)response.StatusCode);
        var error = await JsonAsync(response);
        Assert.False(error.TryGetProperty("resource_id", out _));
        Assert.DoesNotContain(root, error.GetRawText());
        // Reuse of the same key with a valid payload succeeds: the refusal did not reserve the key.
        using var valid = await RequestAsync(HttpMethod.Post, "messages", "{\"text\":\"synthetic valid\"}");
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }

    [Fact]
    public async Task UnicodeBoundaryAndBodyLimitAreIndependentOfStateLimit()
    {
        var text = string.Concat(Enumerable.Repeat("😀", 20000));
        using var accepted = await RequestAsync(HttpMethod.Post, "messages", JsonSerializer.Serialize(new { text }));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        using var read = await client.GetAsync("messages/" + (await JsonAsync(accepted)).GetProperty("resource_id").GetString(), Ct);
        Assert.Equal(text, (await JsonAsync(read)).GetProperty("text").GetString());
        using var tooLong = await RequestAsync(HttpMethod.Post, "messages", JsonSerializer.Serialize(new { text = text + "x" }), "synthetic-long-key");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooLong.StatusCode);
        using var huge = await RequestAsync(HttpMethod.Post, "messages", "{\"text\":\"" + new string('x', 270000) + "\"}", "synthetic-huge-key");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, huge.StatusCode);
    }

    [Fact]
    public async Task MessageIdentityScopeAndMissingKeysHaveTypedErrors()
    {
        using var missing = await client.GetAsync("messages/" + Guid.NewGuid(), Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var malformed = await client.GetAsync("messages/not-an-id", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        using var conversation = await RequestAsync(HttpMethod.Post, "messages", JsonSerializer.Serialize(new
        {
            conversation_id = Guid.NewGuid(),
            text = "Synthetic missing conversation."
        }));
        Assert.Equal(HttpStatusCode.NotFound, conversation.StatusCode);
        using var noKey = await RequestAsync(HttpMethod.Post, "messages", "{\"text\":\"synthetic\"}", "");
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        using var unauthorized = await client.GetAsync("messages/" + Guid.NewGuid(), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    [Fact]
    public async Task ConcurrentHttpRetriesReturnOneMessageAndFullDiaryRemainsDisabled()
    {
        var body = "{\"text\":\"Synthetic concurrent message.\"}";
        var responses = await Task.WhenAll(RequestAsync(HttpMethod.Post, "messages", body), RequestAsync(HttpMethod.Post, "messages", body));
        using var first = responses[0];
        using var second = responses[1];
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal((await JsonAsync(first)).GetRawText(), (await JsonAsync(second)).GetRawText());
        using var capabilities = await client.GetAsync("capabilities", Ct);
        var items = (await JsonAsync(capabilities)).GetProperty("items").EnumerateArray().ToDictionary(x => x.GetProperty("name").GetString()!, x => x.GetProperty("status").GetString());
        Assert.Equal("enabled", items["journal.text"]);
        Assert.Equal("disabled", items["journal"]);
        Assert.Equal("unqualified", items["ai.dialogue"]);
        using var diary = await client.GetAsync("journal", Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, diary.StatusCode);
    }
}

public sealed partial class ApiFlowTests
{
    [Fact]
    public async Task JournalFeedPagesSurviveRestartAndRejectInvalidQueries()
    {
        for (var i = 0; i < 3; i++)
        {
            using var saved = await RequestAsync(HttpMethod.Post, "messages", "{\"text\":\"Synthetic feed entry\"}", "synthetic-http-feed-" + i);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }
        using var firstResponse = await client.GetAsync("messages?limit=1", Ct);
        var first = await JsonAsync(firstResponse);
        Assert.Single(first.GetProperty("items").EnumerateArray());
        var cursor = first.GetProperty("next_cursor").GetString()!;
        await RestartAsync();
        using var next = await client.GetAsync("messages?limit=1&cursor=" + Uri.EscapeDataString(cursor), Ct);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        Assert.NotEqual(first.GetProperty("items")[0].GetProperty("id").GetString(), (await JsonAsync(next)).GetProperty("items")[0].GetProperty("id").GetString());
        foreach (var query in new[] { "limit=0", "limit=101", "limit=abc", "limit=1&limit=2", "unknown=1", "cursor=broken", "limit=2&cursor=" + Uri.EscapeDataString(cursor) })
        {
            using var invalid = await client.GetAsync("messages?" + query, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
    }
}
