using System.Data;
using Memory.Domain;
using Memory.Storage;
using Microsoft.EntityFrameworkCore;
using Memory.Pipeline.Search;
using Npgsql;
using static Memory.Pipeline.Tests.GraphNoteFilterTests;

namespace Memory.Pipeline.Tests;

[Trait("Category", "RankPostgres")]
public sealed class GraphPostgresTests
{
    private const string Variable = "MEMORY_RANK_TEST_DB";

    private sealed class RankingDatabaseFactAttribute : FactAttribute
    {
        public RankingDatabaseFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
                Skip = $"Point {Variable} at a disposable, empty PostgreSQL database to check graph filtering.";
        }
    }

    [RankingDatabaseFact]
    public async Task Filter_before_top_k_preserves_both_boundaries_and_breaks_ties_by_note_id()
    {
        await using var db = new NpgsqlConnection(Environment.GetEnvironmentVariable(Variable));
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();

        // A pre-existing memory schema fails the test before any data is touched.
        // Disposal rolls back the transaction even when an assertion fails.
        await using (var seed = new NpgsqlCommand("""
            CREATE SCHEMA memory;
            CREATE TABLE memory.notes (
                id uuid PRIMARY KEY, project_id uuid NOT NULL, content text NOT NULL,
                created_at timestamptz NOT NULL, superseded_at timestamptz, tags text[], kind smallint, memory_type smallint,
                content_tsv tsvector GENERATED ALWAYS AS (to_tsvector('simple', content)) STORED);
            CREATE TABLE memory.note_entity_mentions (
                note_id uuid, entity_id uuid, project_id uuid NOT NULL, PRIMARY KEY (note_id, entity_id));

            INSERT INTO memory.notes (id, project_id, content, created_at, superseded_at, tags, kind, memory_type)
            SELECT lpad(i::text, 32, '0')::uuid, CASE WHEN i = 7 THEN @other ELSE @project END, 'pickup ' || i,
                   CASE i WHEN 2 THEN @finish WHEN 3 THEN @start - interval '1 second'
                          WHEN 4 THEN @finish + interval '1 second' ELSE @start END,
                   CASE WHEN i = 8 THEN @finish END,
                   CASE i WHEN 2 THEN ARRAY['spring'] WHEN 5 THEN ARRAY['summer'] ELSE ARRAY['winter'] END,
                   CASE i WHEN 2 THEN @pattern WHEN 6 THEN @error ELSE @decision END,
                   CASE i WHEN 2 THEN @procedural WHEN 11 THEN @episodic ELSE @semantic END
            FROM generate_series(1, 11) AS t(i);
            INSERT INTO memory.note_entity_mentions
            SELECT id, entity, CASE WHEN content = 'pickup 9' THEN @other ELSE project_id END
            FROM memory.notes CROSS JOIN unnest(ARRAY[@one, @two, @three]) AS t(entity)
            WHERE (content = 'pickup 1' AND entity <> @three) OR (content = 'pickup 2' AND entity = @three)
               OR content NOT IN ('pickup 1', 'pickup 2', 'pickup 10');
            """, db, tx))
        {
            seed.Parameters.AddWithValue("project", TestProject.Value);
            seed.Parameters.AddWithValue("other", Guid.NewGuid());
            seed.Parameters.AddWithValue("start", Start.ToUniversalTime());
            seed.Parameters.AddWithValue("finish", End.ToUniversalTime());
            seed.Parameters.AddWithValue("pattern", (short)NoteKind.Pattern);
            seed.Parameters.AddWithValue("decision", (short)NoteKind.Decision);
            seed.Parameters.AddWithValue("error", (short)NoteKind.Error);
            seed.Parameters.AddWithValue("semantic", (short)MemoryType.Semantic);
            seed.Parameters.AddWithValue("procedural", (short)MemoryType.Procedural);
            seed.Parameters.AddWithValue("episodic", (short)MemoryType.Episodic);
            seed.Parameters.AddWithValue("one", First.Value);
            seed.Parameters.AddWithValue("two", Second.Value);
            seed.Parameters.AddWithValue("three", Third.Value);
            await seed.ExecuteNonQueryAsync();
        }

        // All the non-matching notes with mentions score higher than either valid one.
        var scores = new Dictionary<EntityId, double> { [Second] = .25, [Third] = .5, [First] = .25 };
        var hits = await GraphNoteFilter.FindAsync(db, TestProject, Request, scores, 2, default);
        Assert.Equal(["pickup 1", "pickup 2"], hits.Select(h => h.Content));
        Assert.All(hits, hit => Assert.Equal(.5, hit.Score));
        Assert.Equal([First, Second], hits[0].RelatedEntities);
        Assert.Equal([Third], hits[1].RelatedEntities);
        var winner = Assert.Single(await GraphNoteFilter.FindAsync(db, TestProject, Request, scores, 1, default));
        Assert.Equal("pickup 1", winner.Content);
        var open = await GraphNoteFilter.FindAsync(db, TestProject, new SearchRequest("trip"), scores, 12, default);
        Assert.Equal(["pickup 3", "pickup 4", "pickup 5", "pickup 6", "pickup 11", "pickup 1", "pickup 2"], open.Select(h => h.Content));
        var after = await GraphNoteFilter.FindAsync(db, TestProject,
            Request with { Until = null }, scores, 10, default);
        Assert.Equal(["pickup 4", "pickup 1", "pickup 2"], after.Select(h => h.Content));
        var before = await GraphNoteFilter.FindAsync(db, TestProject,
            Request with { Since = null }, scores, 10, default);
        Assert.Equal(["pickup 3", "pickup 1", "pickup 2"], before.Select(h => h.Content));
        Assert.Empty(await GraphNoteFilter.FindAsync(db, TestProject,
            Request with { Since = End, Until = Start }, scores, 10, default));
        // A note without an eligible mention still belongs in full-text results.
        var fullText = await HybridSearchPipeline.FullTextSearchAsync(db, TestProject, Request, 10, default);
        Assert.Equal(["pickup 1", "pickup 2", "pickup 9", "pickup 10"], fullText.Select(hit => hit.Content));
        Assert.Empty(fullText[2].Related);
        Assert.Empty(fullText[3].Related);
        var firstTwo = await HybridSearchPipeline.FullTextSearchAsync(db, TestProject, Request, 2, default);
        Assert.Equal(hits.Select(hit => hit.NoteId), firstTwo.Select(hit => hit.NoteId));
        // A database without the optional table remains usable in this transaction.
        Task<bool> HasImages(SearchRequest request) =>
            HybridSearchPipeline.HasImageCandidatesAsync(db, TestProject, request, default);

        Assert.False(await HasImages(Request));
        await using (var images = new NpgsqlCommand("""
            CREATE TABLE memory.image_embeddings (note_id uuid, project_id uuid);
            INSERT INTO memory.image_embeddings
            SELECT id, project_id FROM memory.notes WHERE content IN ('pickup 5', 'pickup 7', 'pickup 8', 'pickup 11');
            INSERT INTO memory.image_embeddings
            SELECT n.id, other.project_id FROM memory.notes n CROSS JOIN memory.notes other
            WHERE n.content = 'pickup 1' AND other.content = 'pickup 7';
            """, db, tx))
        {
            await images.ExecuteNonQueryAsync();
        }
        // Only the summer note is eligible here. The other rows are in a
        // different project or have already been replaced.
        Assert.False(await HasImages(Request));
        Assert.True(await HasImages(Request with { Tags = ["summer"] }));
        Assert.True(await HasImages(Request with { MemoryTypes = [MemoryType.Episodic] }));
        Assert.False(await HasImages(Request with { Tags = ["summer"], Kinds = [NoteKind.Pattern] }));
        Assert.False(await HasImages(Request with { Tags = ["summer"], Until = Start.AddDays(-1) }));
        Assert.False(await HasImages(Request with { Tags = ["summer"], Since = End }));
        await tx.RollbackAsync();
    }

    [RankingDatabaseFact]
    public async Task Search_releases_its_connection_on_success_and_cancellation_and_preserves_a_borrowed_one()
    {
        var options = new DbContextOptionsBuilder<MemoryDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable(Variable), postgres => postgres.UseVector())
            .Options;
        await using var db = new MemoryDbContext(options);
        var connection = db.Database.GetDbConnection();
        Assert.Equal(ConnectionState.Closed, connection.State);
        var during = await db.WithSearchConnectionAsync(conn => Task.FromResult(conn.State), default);
        Assert.Equal(ConnectionState.Open, during);
        Assert.Equal(ConnectionState.Closed, connection.State);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            db.WithSearchConnectionAsync<int>(_ => Task.FromCanceled<int>(new CancellationToken(true)), default));
        Assert.Equal(ConnectionState.Closed, connection.State);

        await using var transaction = await db.Database.BeginTransactionAsync();
        var borrowed = await db.WithSearchConnectionAsync(conn => Task.FromResult(conn), default);
        Assert.Same(connection, borrowed);
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Same(transaction, db.Database.CurrentTransaction);
        await transaction.RollbackAsync();
    }
}
