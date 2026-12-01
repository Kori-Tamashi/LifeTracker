using System.Net;
using System.Text.Json;
using Xunit;

namespace LifeTracker.Host.Tests;

public sealed partial class ApiFlowTests
{
    [Fact]
    public async Task JournalCorrectionReplaySurvivesRestartAndStaleRevisionCannotOverwrite()
    {
        using var accepted = await RequestAsync(HttpMethod.Post, "messages", "{\"text\":\"Synthetic original\"}");
        var id = (await JsonAsync(accepted)).GetProperty("resource_id").GetString();
        using var before = await client.GetAsync("messages/" + id, Ct);
        var original = await JsonAsync(before);
        const string body = "{\"expected_revision\":1,\"text\":\"Synthetic исправление 😀\"}";
        using var changed = await RequestAsync(HttpMethod.Patch, "messages/" + id, body);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var receipt = await JsonAsync(changed);
        Assert.Equal(2, receipt.GetProperty("revision").GetInt32());
        await RestartAsync();
        using var replay = await RequestAsync(HttpMethod.Patch, "messages/" + id, body);
        Assert.Equal(receipt.GetRawText(), (await JsonAsync(replay)).GetRawText());
        using var current = await client.GetAsync("messages/" + id, Ct);
        var record = await JsonAsync(current);
        Assert.Equal("Synthetic исправление 😀", record.GetProperty("text").GetString());
        Assert.Equal(original.GetProperty("recorded_at").GetString(), record.GetProperty("recorded_at").GetString());
        using var stale = await RequestAsync(HttpMethod.Patch, "messages/" + id, body, "synthetic-stale-correction");
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("REVISION_CONFLICT", (await JsonAsync(stale)).GetProperty("code").GetString());
        using var keyConflict = await RequestAsync(HttpMethod.Patch, "messages/" + id,
            "{\"expected_revision\":1,\"text\":\"different\"}");
        Assert.Equal("IDEMPOTENCY_CONFLICT", (await JsonAsync(keyConflict)).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("{}", 400)]
    [InlineData("{\"expected_revision\":0,\"text\":\"changed\"}", 422)]
    [InlineData("{\"expected_revision\":1,\"text\":\" \"}", 422)]
    [InlineData("{\"expected_revision\":1,\"text\":\"Synthetic original\"}", 422)]
    [InlineData("{\"expected_revision\":1,\"text\":\"changed\",\"role\":\"owner\"}", 400)]
    public async Task InvalidJournalCorrectionDoesNotReserveCommand(string body, int status)
    {
        using var accepted = await RequestAsync(HttpMethod.Post, "messages", "{\"text\":\"Synthetic original\"}");
        var path = "messages/" + (await JsonAsync(accepted)).GetProperty("resource_id").GetString();
        using var invalid = await RequestAsync(HttpMethod.Patch, path, body);
        Assert.Equal(status, (int)invalid.StatusCode);
        using var valid = await RequestAsync(HttpMethod.Patch, path, "{\"expected_revision\":1,\"text\":\"Synthetic changed\"}");
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }

    [Fact]
    public async Task CorrectionRejectsMissingIdentityAndPreservesUnicodeBodyAllowance()
    {
        using var missing = await RequestAsync(HttpMethod.Patch, "messages/" + Guid.NewGuid(), "{\"expected_revision\":1,\"text\":\"Synthetic changed\"}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var accepted = await RequestAsync(HttpMethod.Post, "messages", "{\"text\":\"Synthetic original\"}");
        var path = "messages/" + (await JsonAsync(accepted)).GetProperty("resource_id").GetString();
        using var changed = await RequestAsync(HttpMethod.Patch, path,
            JsonSerializer.Serialize(new { expected_revision = 1, text = string.Concat(Enumerable.Repeat("😀", 20000)) }));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        using var huge = await RequestAsync(HttpMethod.Patch, path,
            JsonSerializer.Serialize(new { expected_revision = 2, text = new string('x', 270000) }), "synthetic-oversize-correction");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, huge.StatusCode);
    }
}
