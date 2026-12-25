namespace Memory.Domain;

/// <summary>
/// Fail-closed operational hygiene status for a tenant's active memory store.
/// An empty store never reports <see cref="Healthy"/>.
/// </summary>
public enum HygieneStatus
{
    Empty = 0,
    Healthy = 1,
    Attention = 2,
    Stale = 3,
}

public sealed record HygieneMetrics(
    int ActiveCount,
    int SupersededCount,
    int StaleCount,
    int UntaggedActiveCount,
    int DuplicateRelationCount,
    int ReflectionCount,
    int OlderThanDays = 90);

public sealed record HygieneAssessment(
    HygieneStatus Status,
    bool HasData,
    double? StaleRatioPercent,
    double? UntaggedRatioPercent,
    IReadOnlyList<string> Warnings);

public static class NoteHygieneEvaluator
{
    public const int MinOlderThanDays = 1;
    public const int MaxOlderThanDays = 3650;

    public static HygieneAssessment Evaluate(HygieneMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        if (metrics.OlderThanDays is < MinOlderThanDays or > MaxOlderThanDays)
            throw new ArgumentOutOfRangeException(
                nameof(metrics),
                $"OlderThanDays must be between {MinOlderThanDays} and {MaxOlderThanDays}.");

        var active = Math.Max(0, metrics.ActiveCount);
        var superseded = Math.Max(0, metrics.SupersededCount);
        var stale = Math.Clamp(metrics.StaleCount, 0, active);
        var untagged = Math.Clamp(metrics.UntaggedActiveCount, 0, active);
        var dupRelations = Math.Max(0, metrics.DuplicateRelationCount);

        var warnings = new List<string>();
        if (active == 0)
        {
            warnings.Add(superseded > 0
                ? $"No active notes in scope ({superseded} superseded historical notes) — status is Empty, not Healthy."
                : "No active notes in scope — hygiene cannot be reported as Healthy.");
            return new HygieneAssessment(
                HygieneStatus.Empty,
                HasData: false,
                StaleRatioPercent: null,
                UntaggedRatioPercent: null,
                Warnings: warnings);
        }

        var staleRatio = Math.Round(100.0 * stale / active, 1);
        var untaggedRatio = Math.Round(100.0 * untagged / active, 1);

        if (stale > 0)
            warnings.Add($"{stale} of {active} active notes ({staleRatio:0.0}%) are older than {metrics.OlderThanDays} days.");
        if (untaggedRatio >= 40.0)
            warnings.Add($"{untagged} of {active} active notes ({untaggedRatio:0.0}%) have no tags.");
        if (dupRelations > 0)
            warnings.Add($"{dupRelations} duplicate/superseded-by note relations detected.");

        var status = staleRatio >= 30.0
            ? HygieneStatus.Stale
            : (stale > 0 || untaggedRatio >= 40.0 || dupRelations > 0)
                ? HygieneStatus.Attention
                : HygieneStatus.Healthy;

        return new HygieneAssessment(
            status,
            HasData: true,
            StaleRatioPercent: staleRatio,
            UntaggedRatioPercent: untaggedRatio,
            Warnings: warnings);
    }
}
