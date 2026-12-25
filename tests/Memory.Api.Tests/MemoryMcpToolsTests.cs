using Memory.Domain;
using Memory.Mcp;
using Memory.Pipeline;
using Memory.Pipeline.Skills;
using Memory.Storage;
using Memory.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Memory.Api.Tests;

public sealed class MemoryMcpToolsTests
{
    [Theory]
    [InlineData("semantic", MemoryType.Semantic)]
    [InlineData("PREFERENCE", MemoryType.Preference)]
    [InlineData("procedural", MemoryType.Procedural)]
    [InlineData("document", MemoryType.Document)]
    [InlineData("reflection", MemoryType.Reflection)]
    public void MemoryTools_ParseMemoryType_handles_valid_and_rejects_unknown(string raw, MemoryType expected)
    {
        Assert.Equal(expected, MemoryTools.ParseMemoryType(raw));
        Assert.Null(MemoryTools.ParseMemoryType("not-a-memory-type"));
        Assert.Null(MemoryTools.ParseMemoryType("   "));
    }

    [Theory]
    [InlineData("decision", NoteKind.Decision)]
    [InlineData("LEARNING", NoteKind.Learning)]
    [InlineData("observation", NoteKind.Observation)]
    [InlineData("error", NoteKind.Error)]
    [InlineData("pattern", NoteKind.Pattern)]
    public void MemoryTools_ParseNoteKind_handles_valid_and_rejects_unknown(string raw, NoteKind expected)
    {
        Assert.Equal(expected, MemoryTools.ParseNoteKind(raw));
        Assert.Null(MemoryTools.ParseNoteKind("bogus-kind"));
    }

    [Fact]
    public void MemoryTools_ParseMemoryTypeList_splits_dedupes_and_returns_null_when_all_invalid()
    {
        Assert.Null(MemoryTools.ParseMemoryTypeList(null));
        Assert.Null(MemoryTools.ParseMemoryTypeList("invalid|nope"));

        var parsed = MemoryTools.ParseMemoryTypeList("semantic | EPISODIC\nsemantic, preference");
        Assert.NotNull(parsed);
        Assert.Equal([MemoryType.Semantic, MemoryType.Episodic, MemoryType.Preference], parsed);
    }

    [Fact]
    public void MemoryTools_BuildSmartCallerRoute_returns_null_without_overrides_and_caps_variants_at_5()
    {
        var none = MemoryTools.BuildSmartCallerRoute(
            "query", 20, null, null, null, null,
            null, null, null, null, null, null,
            null, null, null, null);
        Assert.Null(none);

        var route = MemoryTools.BuildSmartCallerRoute(
            "original query", 15, "heavy_rag", null, "relational",
            "v1|v2|v3\nv4|v5|v6|v7",
            useVectorSearch: true, useBm25Search: false, useGraph: true,
            useReranker: true, useQueryExpansion: false, useImageSearch: false,
            vectorWeight: 1.5, bm25Weight: 0.0, graphWeight: 2.0, imageWeight: 0.0);

        Assert.NotNull(route);
        Assert.Equal("original query", route.StandaloneQuery);
        Assert.Equal(SearchMode.HeavyRag, route.Mode);
        Assert.NotNull(route.Variants);
        Assert.Equal(5, route.Variants.Count);
        Assert.Equal(["v1", "v2", "v3", "v4", "v5"], route.Variants);
        Assert.Equal(2.0, route.GraphWeight);
    }

    [Fact]
    public async Task SkillTools_fail_closed_on_invalid_status_outcome_or_missing_tenant()
    {
        var tenant = new AmbientTenantContext();
        var guard = new ThrowingSkillService();

        // Missing tenant MUST throw before touching service
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SkillTools.ListSkillsAsync(guard, tenant, "published"));

        using var _ = tenant.BeginScope(new TenantScope(OrganizationId.New(), UserId.New(), ProjectId.New()));

        var badList = await SkillTools.ListSkillsAsync(guard, tenant, "not_a_status");
        Assert.Empty(badList.Skills);
        Assert.NotNull(badList.Error);
        Assert.Contains("unknown status", badList.Error, StringComparison.OrdinalIgnoreCase);

        var badFeedback = await SkillTools.SkillFeedbackAsync(guard, tenant, "some-skill", "invalid_verdict");
        Assert.False(badFeedback.Success);
        Assert.Contains("unknown outcome", badFeedback.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MemoryTools_SupersedeNote_and_FindRelatedNotes_fail_closed_on_invalid_guid()
    {
        var tenant = new AmbientTenantContext();
        using var _ = tenant.BeginScope(new TenantScope(OrganizationId.New(), UserId.New(), ProjectId.New()));

        await using var db = new MemoryDbContext(new DbContextOptionsBuilder<MemoryDbContext>().Options);

        var sup = await MemoryTools.SupersedeNoteAsync(db, tenant, TimeProvider.System, "not-a-uuid", "cleanup");
        Assert.False(sup.Success);
        Assert.Contains("invalid note id", sup.Message, StringComparison.OrdinalIgnoreCase);

        var related = await MemoryTools.FindRelatedNotesAsync(db, tenant, "not-a-uuid");
        Assert.Empty(related.Relations);
    }

    [Fact]
    public async Task MemoryTools_FindStaleNotes_fails_closed_on_missing_tenant_or_invalid_days()
    {
        var tenant = new AmbientTenantContext();
        await using var db = new MemoryDbContext(new DbContextOptionsBuilder<MemoryDbContext>().Options);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MemoryTools.FindStaleNotesAsync(db, tenant, TimeProvider.System, olderThanDays: 90));

        using var _ = tenant.BeginScope(new TenantScope(OrganizationId.New(), UserId.New(), ProjectId.New()));

        var zeroDays = await MemoryTools.FindStaleNotesAsync(db, tenant, TimeProvider.System, olderThanDays: 0);
        Assert.False(zeroDays.HasData);
        Assert.Null(zeroDays.StaleRatioPercent);
        Assert.Empty(zeroDays.Items);
        Assert.NotNull(zeroDays.Error);

        var hugeDays = await MemoryTools.FindStaleNotesAsync(db, tenant, TimeProvider.System, olderThanDays: 9999);
        Assert.False(hugeDays.HasData);
        Assert.Null(hugeDays.StaleRatioPercent);
        Assert.NotNull(hugeDays.Error);
    }

    [Fact]
    public void NotesExporter_RenderMarkdown_renders_frontmatter_notes_and_handles_empty_corpus()
    {
        var now = new DateTimeOffset(2026, 11, 28, 0, 15, 0, TimeSpan.Zero);
        var emptyMd = Memory.Api.NotesExporter.RenderMarkdown([], now);
        Assert.Contains("activeNoteCount: 0", emptyMd);
        Assert.Contains("No active notes", emptyMd);

        var id = Guid.NewGuid();
        var md = Memory.Api.NotesExporter.RenderMarkdown(
            [new Memory.Api.ExportableNoteItem(id, "Prefer .NET 11 GA and PG 17.", "Decision", "Semantic", ["dotnet11", "pg17"], now)],
            now);
        Assert.Contains("activeNoteCount: 1", md);
        Assert.Contains(id.ToString(), md);
        Assert.Contains("Prefer .NET 11 GA and PG 17.", md);
        Assert.Contains("`dotnet11`, `pg17`", md);
    }

    [Fact]
    public async Task MemoryTools_GetMemoryStats_computes_breakdowns_and_fails_closed_when_empty_or_unscoped()
    {
        var tenant = new AmbientTenantContext();
        await using var db = new MemoryDbContext(new DbContextOptionsBuilder<MemoryDbContext>().Options);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MemoryTools.GetMemoryStatsAsync(db, null!, tenant));

        var empty = MemoryTools.BuildStatsSnapshot([], supersededNotes: 0, episodes: 0, reflections: 0, skills: 0, entities: 0, activeEdges: 0);
        Assert.False(empty.HasData);
        Assert.Equal(0, empty.ActiveNoteCount);
        Assert.Empty(empty.ByMemoryType);
        Assert.Empty(empty.ByNoteKind);

        var populated = MemoryTools.BuildStatsSnapshot(
            [(NoteKind.Decision, MemoryType.Semantic), (NoteKind.Pattern, MemoryType.Preference), (NoteKind.Decision, MemoryType.Semantic)],
            supersededNotes: 2,
            episodes: 5,
            reflections: 1,
            skills: 3,
            entities: 4,
            activeEdges: 7);
        Assert.True(populated.HasData);
        Assert.Equal(3, populated.ActiveNoteCount);
        Assert.Equal(2, populated.SupersededNoteCount);
        Assert.Equal(2, populated.ByMemoryType["Semantic"]);
        Assert.Equal(1, populated.ByMemoryType["Preference"]);
        Assert.Equal(2, populated.ByNoteKind["Decision"]);
        Assert.Equal(1, populated.ByNoteKind["Pattern"]);
        Assert.Equal(7, populated.ActiveEdgeCount);
    }

    private sealed class ThrowingSkillService : ISkillService
    {
        public Task RefreshEmbeddingAsync(SkillId id, CancellationToken ct) => throw new InvalidOperationException("Should not be called.");
        public Task<SkillSaveResult> SaveAsync(SaveSkillRequest request, CancellationToken ct = default) => throw new InvalidOperationException("Should not be called.");
        public Task<SkillSaveResult> ProposeAsync(ProposeSkillRequest request, CancellationToken ct = default) => throw new InvalidOperationException("Should not be called.");
        public Task<Skill?> GetAsync(string name, CancellationToken ct = default) => throw new InvalidOperationException("Should not be called.");
        public Task<IReadOnlyList<Skill>> ListAsync(SkillStatus? status = null, int limit = 100, CancellationToken ct = default) => throw new InvalidOperationException("Should not be called.");
        public Task<IReadOnlyList<Skill>> ListPublishedAsync(CancellationToken ct = default) => throw new InvalidOperationException("Should not be called.");
        public Task<IReadOnlyList<SkillSearchHit>> SearchAsync(string query, int maxResults = 10, bool includeDeprecated = false, CancellationToken ct = default) => throw new InvalidOperationException("Should not be called.");
        public Task<SkillLifecycleResult> PromoteAsync(string name, string actor, CancellationToken ct = default) => throw new InvalidOperationException("Should not be called.");
        public Task<SkillLifecycleResult> DeprecateAsync(string name, string reason, string actor, CancellationToken ct = default) => throw new InvalidOperationException("Should not be called.");
        public Task<SkillLifecycleResult> FeedbackAsync(string name, SkillUsageOutcome outcome, string? detail, string source, CancellationToken ct = default) => throw new InvalidOperationException("Should not be called.");
    }
}
