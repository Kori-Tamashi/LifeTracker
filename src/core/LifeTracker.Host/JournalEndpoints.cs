using System.Text.Json;
using LifeTracker.Journal.Contracts;
using Microsoft.AspNetCore.Http.Features;

namespace LifeTracker.Host;

public sealed record JournalMessageCreateRequest
{
    public Guid? ConversationId { get; init; }
    public string? Text { get; init; }
    public Guid? MediaId { get; init; }
}

internal static class JournalEndpoints
{
    private static void ValidateBody(JsonElement body)
    {
        var text = body.TryGetProperty("text", out var textValue);
        var media = body.TryGetProperty("media_id", out var mediaValue);
        if (text == media) { throw new ArgumentException("Supply exactly one text or media ID."); }
        if ((text && textValue.ValueKind != JsonValueKind.String) || (media && mediaValue.ValueKind != JsonValueKind.String)
            || (body.TryGetProperty("conversation_id", out var conversation) && conversation.ValueKind != JsonValueKind.String))
        {
            throw new JsonException("Message fields must be strings when supplied.");
        }
    }

    public static void Map(WebApplication app, Guid profileId)
    {
        app.MapPost("/api/v1/messages", async (HttpContext context, IAcceptJournalText handler) =>
        {
            // Allow worst-case JSON escaping of 20000 Unicode scalar values, without widening State routes.
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) { size.MaxRequestBodySize = 262144; }
            var body = await ApiTransport.BodyAsync<JournalMessageCreateRequest>(context.Request, context.RequestAborted, ValidateBody);
            if ((body.Text is not null) == (body.MediaId is not null) || body.MediaId == Guid.Empty)
            {
                throw new ArgumentException("Supply exactly one text or media ID.");
            }
            if (body.MediaId is not null)
            {
                await ApiTransport.ErrorAsync(context, 503, "CAPABILITY_UNAVAILABLE", "Обработка медиа пока недоступна.");
                return;
            }
            var receipt = await handler.ExecuteAsync(new(profileId, ApiTransport.CommandId(context.Request),
                LocalApiHost.ScopedKey(context.Request, "journal.text"), body.ConversationId, body.Text!), context.RequestAborted);
            context.Response.Headers.Location = "/api/v1/messages/" + receipt.MessageId.ToString("D");
            await ApiTransport.WriteAsync(context, new ApiReceipt(receipt.CommandId, "completed", receipt.MessageId, receipt.Revision));
        });
        app.MapGet("/api/v1/messages/{id}", async (HttpContext context, string id, IGetJournalMessage query) =>
        {
            if (!Guid.TryParseExact(id, "D", out var identity) || identity == Guid.Empty) { throw new BadHttpRequestException("Invalid message ID."); }
            await ApiTransport.WriteAsync(context, await query.ExecuteAsync(profileId, identity, context.RequestAborted));
        });
    }
}
