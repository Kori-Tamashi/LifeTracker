using LifeTracker.Journal.Contracts;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;

namespace LifeTracker.Presentation.Api;

internal static class JournalAudioEndpoints
{
    private const int MaxBytes = 16 * 1024 * 1024;

    public static void Map(WebApplication app, Guid profileId)
    {
        app.MapPost("/api/v1/media", async (HttpContext context) =>
        {
            var jobs = context.RequestServices.GetService<IJournalAudioJobs>();
            if (jobs is null) { await UnavailableAsync(context); return; }
            if (!string.Equals(context.Request.ContentType, "audio/wav", StringComparison.OrdinalIgnoreCase))
            {
                await ApiTransport.ErrorAsync(context, 415, "VALIDATION_ERROR", "Ожидается аудио WAV.");
                return;
            }
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            {
                limit.MaxRequestBodySize = MaxBytes;
            }
            if (context.Request.ContentLength is null or <= 0 or > MaxBytes)
            {
                throw new BadHttpRequestException("Expected a bounded WAV request body.");
            }
            var key = ApiTransport.ScopedKey(context.Request, "journal.audio");
            var command = ApiTransport.CommandId(context.Request);
            var audio = new byte[(int)context.Request.ContentLength.Value];
            await context.Request.Body.ReadExactlyAsync(audio, context.RequestAborted);
            var receipt = await jobs.AcceptAsync(profileId, command, key, audio, context.RequestAborted);
            context.Response.Headers.Location = "/api/v1/jobs/" + receipt.JobId.ToString("D");
            await ApiTransport.WriteAsync(context, receipt, 202);
        });
        app.MapGet("/api/v1/jobs/{id}", async (HttpContext context, string id) =>
        {
            var jobs = context.RequestServices.GetService<IJournalAudioJobs>();
            if (jobs is null) { await UnavailableAsync(context); return; }
            if (!Guid.TryParseExact(id, "D", out var jobId) || jobId == Guid.Empty)
            {
                throw new BadHttpRequestException("Invalid job ID.");
            }
            var status = await jobs.ReadAsync(profileId, jobId, context.RequestAborted);
            if (status is null)
            {
                await ApiTransport.ErrorAsync(context, 404, "NOT_FOUND", "Задание не найдено.");
                return;
            }
            await ApiTransport.WriteAsync(context, status);
        });
    }

    private static Task UnavailableAsync(HttpContext context) =>
        ApiTransport.ErrorAsync(context, 503, "CAPABILITY_UNAVAILABLE", "Локальная расшифровка пока недоступна.");
}
