using System.Text.Json;
using LifeTracker.Journal.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace LifeTracker.Host.Tests;

public sealed class JournalModelTransportTests
{
    [Theory]
    [InlineData("Сегодня я устал.", false)]
    [InlineData("5 МАРТА я поделился этой новостью.", true)]
    public async Task LocalModelCalendarDateMustAppearInTheSuppliedNote(string ownerText, bool supported)
    {
        const string modelText = "Запись от 05 марта.";
        var ct = TestContext.Current.CancellationToken;
        await using var model = WebApplication.CreateSlimBuilder().Build();
        model.Urls.Add("http://127.0.0.1:0");
        model.MapPost("/v1/chat/completions",
            () => Results.Json(new { choices = new[] { new { message = new { content = modelText } } } }));
        await model.StartAsync(ct);
        using var adapter = new LlamaJournalReplyGenerator(new Uri(model.Urls.Single()).Port);

        var request = new LifeTracker.Journal.Application.JournalReplyRequest(ownerText, []);
        if (supported)
        {
            Assert.Equal(modelText, await adapter.GenerateAsync(request, ct));
        }
        else
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => adapter.GenerateAsync(request, ct));
        }
    }

    [Fact]
    public async Task LocalModelReceivesReadableCyrillicWithoutLosingJsonStructure()
    {
        const string ownerText = """
            Сегодня в дневнике я написал: "Нужен отдых".
            """;
        const string modelText = "Как вы хотите отдохнуть?";
        var ct = TestContext.Current.CancellationToken;
        var captured = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var model = WebApplication.CreateSlimBuilder().Build();
        model.Urls.Add("http://127.0.0.1:0");
        model.MapPost("/v1/chat/completions", async (HttpRequest request) =>
        {
            using var json = await JsonDocument.ParseAsync(request.Body, cancellationToken: request.HttpContext.RequestAborted);
            captured.TrySetResult(json.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
            return Results.Json(new { choices = new[] { new { message = new { content = modelText } } } });
        });
        await model.StartAsync(ct);
        using var adapter = new LlamaJournalReplyGenerator(new Uri(model.Urls.Single()).Port);

        Assert.Equal(modelText, await adapter.GenerateAsync(new(ownerText, []), ct));

        var modelInput = await captured.Task.WaitAsync(ct);
        Assert.Contains("Сегодня в дневнике", modelInput);
        using var prompt = JsonDocument.Parse(modelInput);
        Assert.Equal(ownerText, prompt.RootElement.GetProperty("message").GetString());
        Assert.Empty(prompt.RootElement.GetProperty("memory").EnumerateArray());
    }
}
