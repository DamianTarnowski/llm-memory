namespace Memory.Domain;

public enum AiAutomationMode { Suggest, AutoExecute }

public sealed class SkillPreference
{
    public required ProjectId Project { get; init; }
    public required UserId User { get; init; }
    public required AiAutomationMode Mode { get; set; }
}

/// <summary>Private proposal and audit trail. The published skill stays in the project library.</summary>
public sealed class SkillChange
{
    public required Guid Id { get; init; }
    public required ProjectId Project { get; init; }
    public required UserId User { get; init; }
    public required string Name { get; init; }
    public required string ProposalJson { get; init; }
    public required AiAutomationMode Mode { get; init; }
    public required int BaseVersion { get; init; }
    public Guid? TargetId { get; set; }
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? AppliedAt { get; set; }
    public DateTimeOffset? UndoneAt { get; set; }
}

public sealed record SkillChangeView(Guid Id, string Name, string Description, string Body,
    string? WhenToUse, string? ChangeSummary, string State, int BaseVersion, bool UntrustedInput, DateTimeOffset CreatedAt);
public sealed record SkillReview(bool Enabled, string Mode, IReadOnlyList<SkillChangeView> Changes);
