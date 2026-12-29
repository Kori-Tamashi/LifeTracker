using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LifeTracker.Journal.Contracts;
using LifeTracker.State.Contracts;

namespace LifeTracker.Presentation.Api;

/// <summary>HTTP adapter: maps transport to application ports; owns no storage or composition.</summary>
public static class ApiPipeline
{
    private sealed record Route(string Path, string Method);

    public static void Configure(WebApplication app, Guid profileId, string token)
    {
        var credentialHash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        app.Use(async (context, next) =>
        {
            context.Items["correlation"] = Guid.NewGuid();
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["X-Correlation-ID"] = ((Guid)context.Items["correlation"]!).ToString("D");
            try
            {
                var authorization = context.Request.Headers.Authorization;
                if (authorization.Count != 1 || authorization[0] is not { } header || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                    || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(header[7..])), credentialHash))
                {
                    context.Response.Headers.WWWAuthenticate = "Bearer";
                    await ApiTransport.ErrorAsync(context, 401, "NOT_AUTHORIZED", "Требуется доступ владельца.");
                    return;
                }
                if (context.Request.Host.Host is not ("127.0.0.1" or "localhost")
                    || context.Connection.RemoteIpAddress is { } remote && !IPAddress.IsLoopback(remote))
                {
                    await ApiTransport.ErrorAsync(context, 403, "NOT_AUTHORIZED", "Недопустимый адрес запроса.");
                    return;
                }
                await next(context);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { context.Abort(); }
            catch (Exception error)
            {
                if (context.Response.HasStarted) { context.Abort(); return; }
                var (status, code, message) = error switch
                {
                    JournalMessageNotFoundException => (404, "NOT_FOUND", "Сообщение или разговор не найдены."),
                    BehaviorPatternNotFoundException => (404, "NOT_FOUND", "Наблюдение или основание не найдено."),
                    BehaviorEvidenceConflictException => (409, "REVISION_CONFLICT", "Наблюдение изменено, основание уже учтено или команда конфликтует. Обновите данные."),
                    JournalReplyContextConflictException => (409, "REVISION_CONFLICT", "Запись или её контекст изменились. Запросите ответ повторно."),
                    JournalMessageRevisionConflictException => (409, "REVISION_CONFLICT", "Запись дневника уже изменена."),
                    JournalTextIdempotencyConflictException => (409, "IDEMPOTENCY_CONFLICT", "Команда конфликтует с ранее принятой."),
                    AssessmentNotFoundException => (404, "NOT_FOUND", "Оценка не найдена."),
                    RevisionConflictException => (409, "REVISION_CONFLICT", "Оценка уже изменена."),
                    IdempotencyConflictException => (409, "IDEMPOTENCY_CONFLICT", "Команда конфликтует с ранее принятой."),
                    InvalidJournalCursorException => (400, "VALIDATION_ERROR", "Курсор недействителен; обновите дневник."),
                    InvalidHistoryCursorException => (400, "VALIDATION_ERROR", "Курсор недействителен; обновите историю."),
                    JsonException => (400, "VALIDATION_ERROR", "Некорректный JSON запроса."),
                    BadHttpRequestException bad => (bad.StatusCode == 413 ? 413 : 400, "VALIDATION_ERROR", "Некорректный HTTP-запрос."),
                    JournalAudioConflictException => (409, "IDEMPOTENCY_CONFLICT", "Этот ключ уже использован для другого аудио."),
                    ArgumentException => (422, "VALIDATION_ERROR", "Некорректные значения запроса."),
                    _ => (503, "PROCESSING_UNAVAILABLE", "Обработка временно недоступна.")
                };
                await ApiTransport.ErrorAsync(context, status, code, message);
            }
        });
        app.MapGet("/api/v1/state/current", async (HttpContext context, IGetCurrentState query) =>
            await ApiTransport.WriteAsync(context, await query.ExecuteAsync(profileId, context.RequestAborted)));
        app.MapPost("/api/v1/assessments", async (HttpContext context, IRecordAssessments handler) =>
        {
            var body = await ApiTransport.BodyAsync<AssessmentCreateRequest>(context.Request, context.RequestAborted);
            var receipt = await handler.ExecuteAsync(new(profileId, ApiTransport.CommandId(context.Request), ApiTransport.ScopedKey(context.Request, "record"),
                body.ObservedAt, body.Values, body.Comment), context.RequestAborted);
            await ApiTransport.WriteAsync(context, ApiTransport.Receipt(receipt));
        });
        app.MapPatch("/api/v1/assessments/{id}", async (HttpContext context, string id, IReviseAssessment handler) =>
        {
            if (!Guid.TryParseExact(id, "D", out var identity) || identity == Guid.Empty)
            {
                throw new BadHttpRequestException("Invalid ID.");
            }

            var body = await ApiTransport.BodyAsync<AssessmentReviseRequest>(context.Request, context.RequestAborted);
            var receipt = await handler.ExecuteAsync(new(profileId, ApiTransport.CommandId(context.Request), ApiTransport.ScopedKey(context.Request, "revise:" + identity.ToString("D")),
                identity, body.ExpectedRevision, body.ObservedAt, body.Score, body.Reason), context.RequestAborted);
            await ApiTransport.WriteAsync(context, ApiTransport.Receipt(receipt));
        });
        app.MapGet("/api/v1/assessments", async (HttpContext context, IGetAssessmentHistory query) =>
        {
            var parameters = context.Request.Query;
            if (parameters.Keys.Except(new[] { "from", "to", "limit", "cursor" }, StringComparer.Ordinal).Any()
                || parameters.Any(p => p.Value.Count != 1))
            {
                throw new BadHttpRequestException("Invalid query.");
            }

            var limit = 50;
            if (parameters.TryGetValue("limit", out var value) && !int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out limit))
            {
                throw new BadHttpRequestException("Invalid limit.");
            }

            DateTimeOffset? Date(string name) => parameters.TryGetValue(name, out var text) ? UtcDateTimeConverter.Parse(text.ToString()) : null;
            var page = await query.ExecuteAsync(profileId, Date("from"), Date("to"), limit,
                parameters.TryGetValue("cursor", out var cursor) ? cursor.ToString() : null, context.RequestAborted);
            await ApiTransport.WriteAsync(context, page);
        });
        JournalEndpoints.Map(app, profileId);
        BehaviorPatternEndpoints.Map(app, profileId);
        JournalAudioEndpoints.Map(app, profileId);
        app.MapGet("/api/v1/capabilities", (HttpContext context) => ApiTransport.WriteAsync(context, new
        {
            items = new object[] { new { name = "state", status = "enabled" }, new { name = "activity.apple", status = "unqualified" },
                new { name = "journal", status = "disabled" }, new { name = "journal.text", status = "enabled" }, new { name = "journal.feed", status = "enabled" }, new { name = "journal.correct", status = "enabled" }, new { name = "journal.history", status = "enabled" }, new { name = "journal.behavior", status = "enabled" }, new { name = "ai.dialogue", status = "unqualified" }, new { name = "journal.audio.experimental", status = context.RequestServices.GetService(typeof(IJournalAudioJobs)) is null ? "disabled" : "enabled" }, new { name = "journal.reply.experimental", status = context.RequestServices.GetService(typeof(IGenerateJournalReply)) is null ? "disabled" : "enabled" }, new { name = "finance", status = "disabled" }, new { name = "quests", status = "disabled" } }
        }));
        var enabled = new HashSet<string>(StringComparer.Ordinal) { "GET /state/current", "GET /assessments", "POST /assessments", "PATCH /assessments/{id}", "GET /capabilities", "POST /messages", "GET /messages", "GET /messages/{id}", "PATCH /messages/{id}", "GET /messages/{id}/history", "POST /messages/{id}/reply", "POST /media", "GET /jobs/{id}", "GET /behavior-patterns", "GET /behavior-patterns/{id}", "POST /behavior-patterns/evidence" };
        using var stream = typeof(ApiPipeline).Assembly.GetManifestResourceStream("LifeTracker.Api.Routes.json")!;
        var routes = JsonSerializer.Deserialize<Route[]>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        foreach (var route in routes.Where(r => !enabled.Contains(r.Method + " " + r.Path)))
        {
            app.MapMethods("/api/v1" + route.Path, [route.Method], (HttpContext context) =>
                ApiTransport.ErrorAsync(context, 503, "CAPABILITY_UNAVAILABLE", "Возможность пока недоступна."));
        }

        app.MapFallback("/{**path}", (HttpContext context) => ApiTransport.ErrorAsync(context, 404, "NOT_FOUND", "Маршрут не найден."));
    }
}
