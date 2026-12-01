using System.Net;
using Xunit;

namespace LifeTracker.Host.Tests;

public sealed partial class ApiFlowTests
{
    [Fact]
    public async Task HistoryHttpPagesKeepOriginalTextAfterCorrectionAndRestart()
    {
        using var accepted = await RequestAsync(HttpMethod.Post, "messages", "{\"text\":\"Synthetic original 😀\"}");
        var id = (await JsonAsync(accepted)).GetProperty("resource_id").GetString();
        var path = "messages/" + id;
        using var second = await RequestAsync(HttpMethod.Patch, path, "{\"expected_revision\":1,\"text\":\"Synthetic second\"}");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using var first = await client.GetAsync(path + "/history?limit=1", Ct);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var page = await JsonAsync(first);
        Assert.Equal(id, page.GetProperty("message_id").GetString());
        Assert.Equal(2, page.GetProperty("next_before_revision").GetInt32());
        Assert.Equal("Synthetic second", page.GetProperty("items")[0].GetProperty("text").GetString());
        using var third = await RequestAsync(HttpMethod.Patch, path, "{\"expected_revision\":2,\"text\":\"Synthetic third\"}", "synthetic-history-third");
        Assert.Equal(HttpStatusCode.OK, third.StatusCode);
        await RestartAsync();
        using var older = await client.GetAsync(path + "/history?limit=1&before_revision=2", Ct);
        var last = await JsonAsync(older);
        Assert.Equal("Synthetic original 😀", last.GetProperty("items")[0].GetProperty("text").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, last.GetProperty("next_before_revision").ValueKind);
    }

    [Theory]
    [InlineData("limit=0")]
    [InlineData("limit=101")]
    [InlineData("limit=wrong")]
    [InlineData("limit=1&limit=2")]
    [InlineData("before_revision=0")]
    [InlineData("before_revision=wrong")]
    [InlineData("before_revision=1&before_revision=2")]
    [InlineData("cursor=unsupported")]
    public async Task HistoryRejectsInvalidQueryBeforeReadingData(string query)
    {
        using var response = await client.GetAsync("messages/" + Guid.NewGuid() + "/history?" + query, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task HistoryRequiresCredentialAndDoesNotExposeMissingMessage()
    {
        using var missing = await client.GetAsync("messages/" + Guid.NewGuid() + "/history", Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        using var unauthorized = await client.GetAsync("messages/" + Guid.NewGuid() + "/history", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }
}
