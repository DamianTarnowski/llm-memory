using System.Text.Json;
using Memory.Domain;
using Memory.Storage;
using Memory.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Memory.Pipeline.Skills;

public sealed record SkillChangeSaved(Guid Id, string State, int Version);
public sealed record SkillChangeRefused(string Reason);
public union SkillChangeResult(SkillChangeSaved, SkillChangeRefused);

/// <summary>
/// Proposals are private to the initiating user in this project. A published skill is shared.
/// Only an unchanged base version can be replaced, and undo never rewrites version history.
/// </summary>
public sealed class SkillAutomation(
    ITenantContext tenant,
    MemoryDbContext db,
    ISkillService skills,
    IOptions<SkillsOptions> options,
    TimeProvider clock,
    ILogger<SkillAutomation> logger)
{
    public async Task<SkillReview> ReviewAsync(CancellationToken ct)
    {
        var scope = tenant.Require();
        var mode = await ModeAsync(scope, ct);
        var rows = await db.SkillChanges.AsNoTracking()
            .Where(x => x.Project == scope.Project && x.User == scope.User)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(100).ToListAsync(ct);
        return new(options.Value.Enabled, mode.ToString(), rows.Select(x =>
        {
            var proposal = ReadProposal(x);
            return new SkillChangeView(x.Id, x.Name, proposal.Description, proposal.Body,
                proposal.WhenToUse, proposal.ChangeSummary, State(x), x.BaseVersion, proposal.UntrustedInput, x.CreatedAt);
        }).ToArray());
    }

    public async Task SetModeAsync(AiAutomationMode mode, CancellationToken ct)
    {
        var scope = tenant.Require();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO memory.skill_preferences (project_id, user_id, mode)
            VALUES ({scope.Project.Value}, {scope.User.Value}, {(short)mode})
            ON CONFLICT (project_id, user_id) DO UPDATE SET mode = EXCLUDED.mode
            """, ct);
        Audit(scope, "mode", mode.ToString());
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        finally { db.ChangeTracker.Clear(); }
    }

    internal async Task<SkillChangeResult> SubmitAsync(SaveSkillRequest request, Skill? basis, CancellationToken ct)
    {
        var scope = tenant.Require();
        if (!options.Value.Enabled) return new SkillChangeRefused("Synthesis is disabled.");
        if (!SkillMarkdown.IsValidName(request.Name) || string.IsNullOrWhiteSpace(request.Description) ||
            request.Description.Length > SkillMarkdown.MaxDescriptionLength ||
            string.IsNullOrWhiteSpace(request.Body) || request.Body.Length > 65536 ||
            request.WhenToUse?.Length > 4096 || request.ChangeSummary?.Length > 2048 ||
            request.FrontmatterExtraJson is not null)
            return new SkillChangeRefused("Invalid skill proposal.");
        if (basis is not null && (basis.Project != scope.Project || basis.Name != request.Name ||
            basis.Status != SkillStatus.Published))
            return new SkillChangeRefused("The target must be an existing published version.");

        request = request with { Body = SkillMarkdown.SanitizeBody(request.Body), Publish = true, AsCandidate = false };
        if (string.IsNullOrWhiteSpace(request.Body)) return new SkillChangeRefused("Empty skill after sanitization.");
        var mode = await ModeAsync(scope, ct);
        var change = new SkillChange
        {
            Id = Guid.NewGuid(), Project = scope.Project, User = scope.User,
            Name = request.Name, ProposalJson = JsonSerializer.Serialize(request),
            Mode = mode, BaseVersion = basis?.CurrentVersion ?? 0, TargetId = basis?.Id.Value,
            CreatedAt = clock.GetUtcNow(),
        };
        return await TransitionAsync(change.Id, false, ct, change);
    }

    public Task<SkillChangeResult> ApplyAsync(Guid id, CancellationToken ct) => TransitionAsync(id, false, ct);
    public Task<SkillChangeResult> UndoAsync(Guid id, CancellationToken ct) => TransitionAsync(id, true, ct);

    private async Task<SkillChangeResult> TransitionAsync(
        Guid id, bool undo, CancellationToken ct, SkillChange? submission = null)
    {
        var scope = tenant.Require();
        if (!undo && !options.Value.Enabled) return new SkillChangeRefused("Synthesis is disabled.");
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var change = submission ?? await db.SkillChanges
                .FromSql($"SELECT * FROM memory.skill_changes WHERE id = {id} FOR UPDATE")
                .SingleOrDefaultAsync(c => c.Project == scope.Project && c.User == scope.User, ct);
            if (change is null || change.UndoneAt is not null || (!undo && change.AppliedAt is not null))
                return new SkillChangeRefused("No current change for this action.");

            var now = clock.GetUtcNow();
            var version = change.BaseVersion;
            if (!undo || change.AppliedAt is not null)
            {
                var current = await db.Skills.FromSql($"""
                    SELECT * FROM memory.skills WHERE project_id = {scope.Project.Value} AND name = {change.Name} FOR UPDATE
                    """).AsNoTracking().SingleOrDefaultAsync(ct);
                if (current?.Id.Value != change.TargetId ||
                    (current?.CurrentVersion ?? 0) != change.BaseVersion + (undo ? 1 : 0) ||
                    current is { Status: not SkillStatus.Published })
                    return new SkillChangeRefused("This skill changed. Refresh the library before making a new revision.");

                if (submission is not null)
                {
                    db.SkillChanges.Add(change);
                    Audit(scope, "proposed", change.Id.ToString());
                    var hold = ReadProposal(change).UntrustedInput && options.Value.Security.UntrustedInputForcesReview;
                    if (change.Mode == AiAutomationMode.Suggest || hold)
                    {
                        await db.SaveChangesAsync(ct);
                        await tx.CommitAsync(ct);
                        return new SkillChangeSaved(id, State(change), version);
                    }
                }

                if (undo && change.BaseVersion == 0)
                {
                    var retired = await skills.DeprecateAsync(change.Name, "Undo first publication", scope.User.ToString(), ct);
                    if (!retired.Success) return new SkillChangeRefused(retired.Message);
                }
                else
                {
                    SaveSkillRequest proposal;
                    if (undo)
                    {
                        var snapshot = await db.SkillVersions.AsNoTracking().SingleOrDefaultAsync(
                            v => v.SkillId == current!.Id && v.Version == change.BaseVersion && v.Project == scope.Project, ct);
                        if (snapshot is null) return new SkillChangeRefused("The previous version is unavailable.");
                        proposal = new(snapshot.Name, snapshot.Description, snapshot.Body, snapshot.WhenToUse,
                            snapshot.FrontmatterExtraJson, ChangeSummary: $"Restored version {snapshot.Version}");
                    }

                    else proposal = ReadProposal(change);

                    var saved = await skills.SaveAsync(proposal with
                    {
                        Publish = true, AsCandidate = false, CreatedBy = $"{(undo ? "undo" : "synthesis")}:{scope.User}",
                    }, ct);
                    if (!saved.Success || saved.Status != SkillStatus.Published)
                        return new SkillChangeRefused(saved.Message);
                    version = saved.Version;
                    change.TargetId = Guid.Parse(saved.SkillId!);
                }
            }

            if (undo) change.UndoneAt = now;
            else change.AppliedAt = now;
            Audit(scope, State(change), change.Id.ToString());
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (change.AppliedAt is not null && change.TargetId is { } target && !(undo && change.BaseVersion == 0))
            {
                // Publication is already durable. A cancelled vector refresh must not turn it into a failed write.
                try { await skills.RefreshEmbeddingAsync(new SkillId(target), ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    logger.LogInformation("Skill {Id} was saved. Vector refresh cancelled.", target);
                }
            }
            return new SkillChangeSaved(change.Id, State(change), version);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return new SkillChangeRefused("A newer skill with this name exists.");
        }
        finally
        {
            // A synthesis run handles several proposals in this scope, even after a rollback.
            db.ChangeTracker.Clear();
        }
    }

    private async Task<AiAutomationMode> ModeAsync(TenantScope scope, CancellationToken ct) =>
        await db.SkillPreferences.AsNoTracking().Where(p => p.Project == scope.Project && p.User == scope.User)
            .Select(p => (AiAutomationMode?)p.Mode).SingleOrDefaultAsync(ct) ?? options.Value.AutomationMode;

    private void Audit(TenantScope scope, string action, string detail)
    {
        var now = clock.GetUtcNow();
        db.Episodes.Add(new Episode
        {
            Id = EpisodeId.New(), Project = scope.Project, Source = "skill_automation",
            Content = $"Skill automation {action} · {detail}", OccurredAt = now, IngestedAt = now,
            Metadata = new() { ["actor"] = scope.User.ToString(), ["action"] = action },
        });
    }

    private static SaveSkillRequest ReadProposal(SkillChange change) =>
        JsonSerializer.Deserialize<SaveSkillRequest>(change.ProposalJson) ??
            throw new InvalidDataException("Invalid stored skill proposal.");

    private static string State(SkillChange change) =>
        change.UndoneAt is not null ? (change.AppliedAt is null ? "Dismissed" : "Undone") :
        change.AppliedAt is null ? "Suggested" : "Applied";
}
