using LifeTracker.Journal.Contracts;
using Microsoft.AspNetCore.Http.Features;

namespace LifeTracker.Presentation.Api;

public sealed record BehaviorEvidenceRequest
{
    public Guid? PatternId { get; init; }
    public int? ExpectedPatternRevision { get; init; }
    public string? Title { get; init; }
    public required Guid MessageId { get; init; }
    public required int ExpectedMessageRevision { get; init; }
    public Guid? ExtractionId { get; init; }
    public required string Description { get; init; }
    public required string Quote { get; init; }
    public required DateOnly OccurredOn { get; init; }
    public Guid? EpisodeId { get; init; }
    public required bool Occurred { get; init; }
    public required bool Contradicts { get; init; }
}

internal static class BehaviorPatternEndpoints
{
    public static void Map(WebApplication app, Guid profileId)
    {
        app.MapGet("/api/v1/behavior-patterns", async (HttpContext context, IReadBehaviorPatterns query) =>
        {
            if (context.Request.Query.Count != 0) { throw new BadHttpRequestException("Unsupported observation query."); }
            await ApiTransport.WriteAsync(context, await query.ListAsync(profileId, context.RequestAborted));
        });
        app.MapGet("/api/v1/behavior-patterns/{id}", async (HttpContext context, string id, IReadBehaviorPatterns query) =>
        {
            if (!Guid.TryParseExact(id, "D", out var identity) || identity == Guid.Empty || context.Request.Query.Count != 0)
            {
                throw new BadHttpRequestException("Invalid observation identity or query.");
            }
            await ApiTransport.WriteAsync(context, await query.GetAsync(profileId, identity, context.RequestAborted));
        });
        app.MapPost("/api/v1/behavior-patterns/evidence", async (HttpContext context, IPutBehaviorEvidence handler) =>
        {
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) { size.MaxRequestBodySize = 262144; }
            var body = await ApiTransport.BodyAsync<BehaviorEvidenceRequest>(context.Request, context.RequestAborted);
            var receipt = await handler.ExecuteAsync(new(profileId, ApiTransport.CommandId(context.Request),
                ApiTransport.ScopedKey(context.Request, "journal.behavior.evidence"), body.PatternId, body.ExpectedPatternRevision,
                body.Title, body.MessageId, body.ExpectedMessageRevision, body.ExtractionId, body.Description, body.Quote,
                body.OccurredOn, body.EpisodeId, body.Occurred, body.Contradicts), context.RequestAborted);
            context.Response.Headers.Location = "/api/v1/behavior-patterns/" + receipt.PatternId.ToString("D");
            await ApiTransport.WriteAsync(context, new ApiReceipt(receipt.CommandId, "completed", receipt.PatternId, receipt.Revision));
        });
    }
}
