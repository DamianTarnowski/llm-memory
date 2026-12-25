using Memory.Domain;
using Memory.Pipeline.Search;
using Npgsql;

namespace Memory.Pipeline.Tests;

[Trait("Category", "Rank")]
public sealed class GraphNoteFilterTests
{
    internal static readonly ProjectId TestProject = new(Guid.NewGuid());
    internal static readonly EntityId First = new(Guid.Parse("10000000-0000-0000-0000-000000000001"));
    internal static readonly EntityId Second = new(Guid.Parse("10000000-0000-0000-0000-000000000002"));
    internal static readonly EntityId Third = new(Guid.Parse("10000000-0000-0000-0000-000000000003"));
    internal static readonly DateTimeOffset Start = new(2026, 12, 25, 9, 0, 0, TimeSpan.FromHours(1));
    internal static readonly DateTimeOffset End = Start.AddHours(8);
    internal static readonly SearchRequest Request = new(
        "pickup", Tags: ["winter", "spring"], Since: Start, Until: End, Kinds: [NoteKind.Decision, NoteKind.Pattern],
        MemoryTypes: [MemoryType.Semantic, MemoryType.Procedural]);

    [Fact]
    public void Shared_filters_bind_utc_timestamps_and_arrays_before_the_limit()
    {
        using var cmd = GraphNoteFilter.CreateCommand(TestProject, Request, new Dictionary<EntityId, double> { [First] = 1 }, 5);
        var sql = cmd.CommandText;
        int offset = sql.IndexOf(" GROUP BY", StringComparison.Ordinal);
        Assert.True(offset > 0);
        Assert.Contains("n.project_id = m.project_id", sql[..offset]);
        Assert.Contains("n.superseded_at IS NULL AND n.project_id = @project", sql[..offset]);
        Assert.Contains("n.tags && @tags", sql[..offset]);
        Assert.Contains("n.kind = ANY(@kinds)", sql[..offset]);
        Assert.Contains("n.memory_type = ANY(@memory_types)", sql[..offset]);
        Assert.Equal([(short)MemoryType.Semantic, (short)MemoryType.Procedural],
            Assert.IsType<short[]>(cmd.Parameters["memory_types"].Value));
        Assert.Contains("n.created_at >= @since", sql[..offset]);
        Assert.Contains("n.created_at <= @until", sql[..offset]);
        Assert.Equal(TestProject.Value, cmd.Parameters["project"].Value);
        Assert.Equal(5, cmd.Parameters["limit"].Value);
        Assert.Equal(["winter", "spring"], Assert.IsType<string[]>(cmd.Parameters["tags"].Value));
        Assert.Equal([(short)NoteKind.Decision, (short)NoteKind.Pattern],
            Assert.IsType<short[]>(cmd.Parameters["kinds"].Value));
        Assert.True(Start.ToUniversalTime().EqualsExact(Assert.IsType<DateTimeOffset>(cmd.Parameters["since"].Value)));
        Assert.True(End.ToUniversalTime().EqualsExact(Assert.IsType<DateTimeOffset>(cmd.Parameters["until"].Value)));
    }

    [Fact]
    public void Empty_filters_leave_the_project_and_active_note_check_in_place()
    {
        using var cmd = GraphNoteFilter.CreateCommand(TestProject, new SearchRequest("trip", Tags: [], Kinds: []),
            new Dictionary<EntityId, double> { [First] = 1 }, 5);
        Assert.Contains("n.superseded_at IS NULL AND n.project_id = @project", cmd.CommandText);
        Assert.DoesNotContain("n.tags", cmd.CommandText);
        Assert.DoesNotContain("n.kind", cmd.CommandText);
        Assert.DoesNotContain("n.memory_type", cmd.CommandText);
        Assert.DoesNotContain("n.created_at", cmd.CommandText);
        Assert.Equal(4, cmd.Parameters.Count);
    }

    [Fact]
    public void Only_entities_with_mass_are_sent_and_each_keeps_its_own_weight()
    {
        var scores = new Dictionary<EntityId, double> { [Second] = .125, [Third] = 0, [First] = .25 };
        using var cmd = GraphNoteFilter.CreateCommand(TestProject, Request, scores, 2);
        var entities = Assert.IsType<Guid[]>(cmd.Parameters["entities"].Value);
        var weights = Assert.IsType<double[]>(cmd.Parameters["weights"].Value);
        Assert.Equal(2, entities.Length);
        Assert.Equal(entities.Length, weights.Length);
        Assert.DoesNotContain(Third.Value, entities);
        for (int i = 0; i < entities.Length; i++)
            Assert.Equal(scores[new EntityId(entities[i])], weights[i]);
    }

    [Fact]
    public async Task Missing_candidates_or_nonpositive_limit_never_require_an_open_database()
    {
        await using var closed = new NpgsqlConnection();
        var scores = new Dictionary<EntityId, double>();
        Task<IReadOnlyList<GraphRetrievalHit>> Read(int limit) =>
            GraphNoteFilter.FindAsync(closed, TestProject, Request, scores, limit, default);

        Assert.Empty(await Read(2));
        scores[First] = -1;
        scores[Second] = double.NaN;
        scores[Third] = double.PositiveInfinity;
        Assert.Empty(await Read(2));
        scores[First] = .25;
        Assert.Empty(await Read(0));
        Assert.Empty(await Read(-1));
    }
}
