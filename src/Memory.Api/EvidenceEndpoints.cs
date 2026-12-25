using Memory.Domain;
using Memory.Pipeline;

namespace Memory.Api;

internal static class EvidenceEndpoints
{
    public static void MapEvidence(this WebApplication app)
    {
        app.MapPost("/api/recall", async Task<IResult> (
            RecallRequest request, EvidenceService service, CancellationToken ct) =>
        {
            var result = await service.RecallAsync(request, ct);
            return result switch
            {
                EvidencePacket packet => Results.Bytes(packet.ToUtf8(), "application/json; charset=utf-8"),
                InvalidRecall problem => Results.BadRequest(problem),
                null => throw new InvalidOperationException("Missing recall result."),
            };
        }).WithSummary("Recall active note excerpts within a UTF-8 JSON budget")
          .Produces<EvidencePacket>().Produces<InvalidRecall>(400).RequireRateLimiting("memory-api");

        app.MapPost("/api/recall/verify", (QuoteCheck check, EvidenceService service, CancellationToken ct) =>
            service.VerifyAsync(check, ct))
            .WithSummary("Verify a verbatim range in an active project note")
            .RequireRateLimiting("memory-api");
    }
}
