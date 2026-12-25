using Memory.Domain;

namespace Memory.Domain.Tests;

public sealed class NoteHygieneEvaluatorTests
{
    [Fact]
    public void EmptyStore_FailsClosedAsEmpty_NeverHealthy()
    {
        var res = NoteHygieneEvaluator.Evaluate(new HygieneMetrics(
            ActiveCount: 0,
            SupersededCount: 0,
            StaleCount: 0,
            UntaggedActiveCount: 0,
            DuplicateRelationCount: 0,
            ReflectionCount: 0,
            OlderThanDays: 90));

        Assert.Equal(HygieneStatus.Empty, res.Status);
        Assert.False(res.HasData);
        Assert.Null(res.StaleRatioPercent);
        Assert.Null(res.UntaggedRatioPercent);
        Assert.NotEmpty(res.Warnings);
    }

    [Fact]
    public void OnlySupersededNotes_StillReportsEmpty_NotHealthy()
    {
        var res = NoteHygieneEvaluator.Evaluate(new HygieneMetrics(
            ActiveCount: 0,
            SupersededCount: 5,
            StaleCount: 0,
            UntaggedActiveCount: 0,
            DuplicateRelationCount: 0,
            ReflectionCount: 2));

        Assert.Equal(HygieneStatus.Empty, res.Status);
        Assert.False(res.HasData);
        Assert.Contains(res.Warnings, w => w.Contains("5 superseded", StringComparison.Ordinal));
    }

    [Fact]
    public void FreshTaggedNotesWithNoDuplicates_ReportsHealthy()
    {
        var res = NoteHygieneEvaluator.Evaluate(new HygieneMetrics(
            ActiveCount: 20,
            SupersededCount: 3,
            StaleCount: 0,
            UntaggedActiveCount: 2,
            DuplicateRelationCount: 0,
            ReflectionCount: 4));

        Assert.Equal(HygieneStatus.Healthy, res.Status);
        Assert.True(res.HasData);
        Assert.Equal(0.0, res.StaleRatioPercent);
        Assert.Equal(10.0, res.UntaggedRatioPercent);
        Assert.Empty(res.Warnings);
    }

    [Fact]
    public void HighUntaggedOrModerateStale_ReportsAttention()
    {
        var res = NoteHygieneEvaluator.Evaluate(new HygieneMetrics(
            ActiveCount: 10,
            SupersededCount: 0,
            StaleCount: 2,
            UntaggedActiveCount: 5,
            DuplicateRelationCount: 1,
            ReflectionCount: 0,
            OlderThanDays: 60));

        Assert.Equal(HygieneStatus.Attention, res.Status);
        Assert.True(res.HasData);
        Assert.Equal(20.0, res.StaleRatioPercent);
        Assert.Equal(50.0, res.UntaggedRatioPercent);
        Assert.Equal(3, res.Warnings.Count);
    }

    [Fact]
    public void ThirtyPercentOrMoreStale_ReportsStale()
    {
        var res = NoteHygieneEvaluator.Evaluate(new HygieneMetrics(
            ActiveCount: 10,
            SupersededCount: 1,
            StaleCount: 3,
            UntaggedActiveCount: 0,
            DuplicateRelationCount: 0,
            ReflectionCount: 1));

        Assert.Equal(HygieneStatus.Stale, res.Status);
        Assert.Equal(30.0, res.StaleRatioPercent);
    }

    [Fact]
    public void InvalidOlderThanDays_ThrowsArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NoteHygieneEvaluator.Evaluate(new HygieneMetrics(1, 0, 0, 0, 0, 0, OlderThanDays: 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NoteHygieneEvaluator.Evaluate(new HygieneMetrics(1, 0, 0, 0, 0, 0, OlderThanDays: 4000)));
    }
}
