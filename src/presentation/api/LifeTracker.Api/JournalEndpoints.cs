using System.Globalization;
using System.Text.Json;
using LifeTracker.Journal.Contracts;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;

namespace LifeTracker.Presentation.Api;

public sealed record JournalMessageCreateRequest
{
    public Guid? ConversationId { get; init; }
    public string? Text { get; init; }
    public Guid? MediaId { get; init; }
}
public sealed record JournalReplyRequest(int ExpectedRevision);
public sealed record JournalMessageCorrectRequest(int ExpectedRevision, string Text);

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
                ApiTransport.ScopedKey(context.Request, "journal.text"), body.ConversationId, body.Text!), context.RequestAborted);
            context.Response.Headers.Location = "/api/v1/messages/" + receipt.MessageId.ToString("D");
            await ApiTransport.WriteAsync(context, new ApiReceipt(receipt.CommandId, "completed", receipt.MessageId, receipt.Revision));
        });
        app.MapGet("/api/v1/messages", async (HttpContext context, IListJournalMessages query) =>
        {
            var parameters = context.Request.Query;
            if (parameters.Keys.Except(new[] { "limit", "cursor" }, StringComparer.Ordinal).Any() || parameters.Any(p => p.Value.Count != 1))
            {
                throw new BadHttpRequestException("Invalid feed query.");
            }
            var limit = 50;
            if (parameters.TryGetValue("limit", out var value) && !int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out limit))
            {
                throw new BadHttpRequestException("Invalid feed limit.");
            }
            if (limit is < 1 or > 100) { throw new BadHttpRequestException("Invalid feed limit."); }
            await ApiTransport.WriteAsync(context, await query.ExecuteAsync(profileId, limit,
                parameters.TryGetValue("cursor", out var cursor) ? cursor.ToString() : null, context.RequestAborted));
        });
        app.MapGet("/api/v1/messages/{id}", async (HttpContext context, string id, IGetJournalMessage query) =>
        {
            if (!Guid.TryParseExact(id, "D", out var identity) || identity == Guid.Empty) { throw new BadHttpRequestException("Invalid message ID."); }
            await ApiTransport.WriteAsync(context, await query.ExecuteAsync(profileId, identity, context.RequestAborted));
        });
        app.MapPatch("/api/v1/messages/{id}", async (HttpContext context, string id, ICorrectJournalText handler) =>
        {
            if (!Guid.TryParseExact(id, "D", out var identity) || identity == Guid.Empty) { throw new BadHttpRequestException("Invalid message ID."); }
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) { size.MaxRequestBodySize = 262144; }
            var body = await ApiTransport.BodyAsync<JournalMessageCorrectRequest>(context.Request, context.RequestAborted);
            var receipt = await handler.ExecuteAsync(new(profileId, ApiTransport.CommandId(context.Request),
                ApiTransport.ScopedKey(context.Request, "journal.correct"), identity, body.ExpectedRevision, body.Text), context.RequestAborted);
            await ApiTransport.WriteAsync(context, new ApiReceipt(receipt.CommandId, "completed", receipt.MessageId, receipt.Revision));
        });
        app.MapPost("/api/v1/messages/{id}/reply", async (HttpContext context, string id) =>
        {
            if (!Guid.TryParseExact(id, "D", out var identity) || identity == Guid.Empty)
            {
                throw new BadHttpRequestException("Invalid message ID.");
            }
            var generator = context.RequestServices.GetService<IGenerateJournalReply>();
            if (generator is null)
            {
                await ApiTransport.ErrorAsync(context, 503, "CAPABILITY_UNAVAILABLE", "Локальный ответ дневника пока недоступен.");
                return;
            }
            _ = ApiTransport.ScopedKey(context.Request, "journal.reply");
            var body = await ApiTransport.BodyAsync<JournalReplyRequest>(context.Request, context.RequestAborted);
            var reply = await generator.GenerateAsync(profileId, identity, body.ExpectedRevision, context.RequestAborted)
                ?? throw new JournalMessageRevisionConflictException();
            await ApiTransport.WriteAsync(context, reply);
        });
        app.MapGet("/api/v1/messages/{id}/history", async (HttpContext context, string id, IGetJournalTextHistory query) =>
        {
            if (!Guid.TryParseExact(id, "D", out var identity) || identity == Guid.Empty) { throw new BadHttpRequestException("Invalid message ID."); }
            var values = context.Request.Query;
            if (values.Keys.Except(new[] { "limit", "before_revision" }, StringComparer.Ordinal).Any() || values.Any(v => v.Value.Count != 1))
            {
                throw new BadHttpRequestException("Invalid history query.");
            }
            var limit = 25;
            int? before = null;
            if ((values.TryGetValue("limit", out var l) && !int.TryParse(l, NumberStyles.Integer, CultureInfo.InvariantCulture, out limit))
                || limit is < 1 or > 100) { throw new BadHttpRequestException("Invalid history limit."); }
            if (values.TryGetValue("before_revision", out var b))
            {
                if (!int.TryParse(b, NumberStyles.Integer, CultureInfo.InvariantCulture, out var revision) || revision < 1)
                {
                    throw new BadHttpRequestException("Invalid history boundary.");
                }
                before = revision;
            }
            await ApiTransport.WriteAsync(context, await query.ExecuteAsync(profileId, identity, limit, before, context.RequestAborted));
        });
    }
}
