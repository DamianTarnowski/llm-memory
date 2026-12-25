using Memory.Domain;
using Memory.Pipeline.Skills;

namespace Memory.Api;

internal static class SkillAutomationEndpoints
{
    internal sealed record ModeRequest(string Mode);

    public static void MapSkillAutomation(this WebApplication app)
    {
        var group = app.MapGroup("/api/skill-automation").RequireRateLimiting("memory-api");
        group.MapGet("/", (SkillAutomation service, CancellationToken ct) => service.ReviewAsync(ct));

        group.MapPut("/mode", async Task<IResult> (ModeRequest request, SkillAutomation service, CancellationToken ct) =>
        {
            if (request.Mode is not ("Suggest" or "AutoExecute"))
                return Results.BadRequest(new { error = "Choose Suggest or AutoExecute." });
            await service.SetModeAsync(Enum.Parse<AiAutomationMode>(request.Mode), ct);
            return Results.NoContent();
        });

        group.MapPost("/{id:guid}/apply", async (Guid id, SkillAutomation service, CancellationToken ct) =>
            Response(await service.ApplyAsync(id, ct)));
        group.MapPost("/{id:guid}/undo", async (Guid id, SkillAutomation service, CancellationToken ct) =>
            Response(await service.UndoAsync(id, ct)));
    }

    private static IResult Response(SkillChangeResult result) => result switch
    {
        SkillChangeSaved saved => Results.Ok(saved),
        SkillChangeRefused problem => Results.Conflict(problem),
        null => throw new InvalidOperationException("Missing skill change result."),
    };
}
