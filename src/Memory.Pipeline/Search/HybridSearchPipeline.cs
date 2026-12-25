using System.Text;
using Memory.Domain;
using Memory.Llm;
using Memory.Storage;
using Memory.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Memory.Pipeline.Search;

internal sealed class HybridSearchPipeline(
    ITenantContext tenant,
    MemoryDbContext db,
    ILlmGateway llm,
    IReranker reranker,
    IGraphRetriever graphRetriever,
    IQueryExpander queryExpander,
    IQueryRouter queryRouter,
    ImageEmbedderHolder imageEmbedderHolder,
    IOptions<TimeDecayOptions> timeDecayOptions,
    IOptions<AbstentionOptions> abstentionOptions,
    TimeProvider time) : ISearchPipeline
{
    private const int CandidateMultiplier = 4;     // pull 4× max from each retriever before fusion
    private const int RrfK = SearchFusion.DefaultK;

    public async Task<SearchResult> SearchAsync(SearchRequest request, CancellationToken ct = default)
    {
        var project = tenant.Require().Project;

        if (string.IsNullOrWhiteSpace(request.Query))
        {
            return new SearchResult(Array.Empty<SearchHit>(), 0);
        }

        var route = await queryRouter.RouteAsync(request, ct).ConfigureAwait(false);
        if (!route.ShouldSearch)
        {
            return new SearchResult(
                Array.Empty<SearchHit>(),
                0,
                Abstain: true,
                AbstainReason: route.SkipReason ?? "Router skipped retrieval.",
                Route: route.ToTrace(request.Query, Array.Empty<string>()));
        }

        var routeLimit = route.MaxResults > 0 ? route.MaxResults : request.MaxResults;
        var effectiveMaxResults = Math.Clamp(Math.Min(request.MaxResults, routeLimit), 1, 100);
        var useVectors = route.UseVectorSearch && route.VectorWeight > 0;
        route = route with
        {
            MaxResults = effectiveMaxResults,
            UseVectorSearch = useVectors,
            UseBm25Search = route.UseBm25Search && route.Bm25Weight > 0,
            UseGraph = route.UseGraph && route.GraphWeight > 0,
            UseImageSearch = route.UseImageSearch && route.ImageWeight > 0,
            UseQueryExpansion = useVectors && route.UseQueryExpansion
        };
        var effectiveRequest = request with
        {
            Query = route.StandaloneQuery,
            MaxResults = effectiveMaxResults,
        };
        var candidateLimit = Math.Max(20, effectiveRequest.MaxResults * CandidateMultiplier);

        // Optional query routing + expansion. The effective standalone query stays
        // variants[0]. Router/expander variants feed vector recall; BM25/graph use
        // the canonical standalone query for precision and explainability.
        var variants = await BuildQueryVariantsAsync(effectiveRequest.Query, route, ct).ConfigureAwait(false);
        var routeTrace = route.ToTrace(request.Query, variants);

        // Do the provider work outside our database reads. The image probe
        // borrows a connection only long enough to check for matching rows.
        var vectors = new List<Pgvector.Vector>(variants.Count);
        if (useVectors)
        {
            var embeddings = await llm.GetEmbeddings()
                .GenerateAsync(variants.ToList(), cancellationToken: ct)
                .ConfigureAwait(false);
            for (int i = 0; i < variants.Count; i++)
                vectors.Add(new Pgvector.Vector(embeddings[i].Vector.ToArray()));
        }
        var hints = route.UseGraph
            ? await graphRetriever.ExtractHintsAsync(effectiveRequest.Query, ct).ConfigureAwait(false)
            : Array.Empty<string>();
        var imageVector = route.UseImageSearch
            ? await EmbedImageQueryAsync(project, effectiveRequest, ct).ConfigureAwait(false)
            : null;

        var candidates = await db.WithSearchConnectionAsync(async conn =>
        {
            // Database commands run sequentially on the tenant's EF connection.
            var vectorPerVariant = new List<List<RankedHit>>(vectors.Count);
            foreach (var vector in vectors)
            {
                var hits = await VectorSearchAsync(conn, project, vector, effectiveRequest, candidateLimit, ct)
                    .ConfigureAwait(false);
                vectorPerVariant.Add(hits);
            }
            var vectorHits = RrfFuser.MergeVectorStreams(vectorPerVariant, RrfK);
            var fullTextHits = route.UseBm25Search
                ? await FullTextSearchAsync(conn, project, effectiveRequest, candidateLimit, ct).ConfigureAwait(false)
                : [];
            var graph = hints.Count > 0
                ? await graphRetriever.RetrieveAsync(conn, effectiveRequest, hints, candidateLimit, ct).ConfigureAwait(false)
                : Array.Empty<GraphRetrievalHit>();
            var graphHits = graph
                .Select((h, i) => new RankedHit(h.NoteId, h.Content, i + 1, 1.0 - h.Score,
                    h.RelatedEntities, FromVector: false, FromBm25: false))
                .ToList();
            var images = await ImageVectorSearchAsync(conn, project, imageVector, effectiveRequest, candidateLimit, ct)
                .ConfigureAwait(false);

            var weights = new RetrievalWeights(route.VectorWeight, route.Bm25Weight, route.GraphWeight, route.ImageWeight);
            var fused = RrfFuser.Fuse(vectorHits, fullTextHits, graphHits, images, RrfK, weights);
            var decayed = await ApplyTimeDecayAsync(fused, ct).ConfigureAwait(false);
            return (Total: fused.Count, Ranked: decayed);
        }, ct).ConfigureAwait(false);

        var reranked = route.UseReranker
            ? await reranker.RerankAsync(effectiveRequest.Query, candidates.Ranked, ct).ConfigureAwait(false)
            : candidates.Ranked;
        return SearchWindow.Select(reranked, candidates.Total, effectiveRequest, abstentionOptions.Value)
            with { Route = routeTrace };
    }

    private async Task<IReadOnlyList<string>> BuildQueryVariantsAsync(
        string query,
        QueryRoute route,
        CancellationToken ct)
    {
        if (!route.UseVectorSearch) return [query];
        var variants = new List<string> { query };

        if (route.Variants is { Count: > 0 })
        {
            variants.AddRange(route.Variants);
        }

        if (route.UseQueryExpansion)
        {
            var expanded = await queryExpander.ExpandAsync(query, ct).ConfigureAwait(false);
            variants.AddRange(expanded);
        }

        return variants
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToArray();
    }

    private async Task<IReadOnlyList<SearchHit>> ApplyTimeDecayAsync(IReadOnlyList<SearchHit> hits, CancellationToken ct)
    {
        var opts = timeDecayOptions.Value;
        if (!opts.Enabled || hits.Count == 0) return hits;

        var noteIds = hits.Select(h => h.NoteId.Value).ToArray();
        var ages = await db.Notes
            .FromSql($"SELECT * FROM memory.notes WHERE id = ANY({noteIds})")
            .Select(n => new { n.Id, n.CreatedAt })
            .ToListAsync(ct).ConfigureAwait(false);
        var ageLookup = ages.ToDictionary(n => n.Id, n => n.CreatedAt);

        var now = time.GetUtcNow();
        var lambda = Math.Log(2.0) / Math.Max(0.001, opts.HalfLifeDays);

        return hits
            .Select(h =>
            {
                if (!ageLookup.TryGetValue(h.NoteId, out var createdAt)) return h;
                var ageDays = Math.Max(0.0, (now - createdAt).TotalDays);
                var multiplier = Math.Max(opts.MinMultiplier, Math.Exp(-lambda * ageDays));
                return h with { Score = h.Score * multiplier };
            })
            .OrderByDescending(h => h.Score)
            .ToList();
    }

    private static async Task<List<RankedHit>> VectorSearchAsync(
        NpgsqlConnection conn,
        ProjectId project,
        Pgvector.Vector queryVector,
        SearchRequest request,
        int limit,
        CancellationToken ct)
    {
        var sql = new StringBuilder("""
            SELECT n.id,
                   n.content,
                   ne.embedding <=> @query AS distance,
                   COALESCE(
                     (SELECT array_agg(m.entity_id ORDER BY m.entity_id)
                      FROM memory.note_entity_mentions m
                      WHERE m.note_id = n.id AND m.project_id = n.project_id),
                     ARRAY[]::uuid[]) AS related_entity_ids
            FROM memory.notes n
            JOIN memory.note_embeddings ne ON ne.note_id = n.id AND ne.project_id = n.project_id
            WHERE n.superseded_at IS NULL
            """);

        await using var cmd = new NpgsqlCommand { Connection = conn };
        cmd.Parameters.AddWithValue("query", queryVector);
        cmd.Parameters.AddWithValue("limit", limit);
        SearchFilters.AppendFilters(sql, cmd, project, request);
        sql.Append(" ORDER BY distance ASC, n.id LIMIT @limit");
        cmd.CommandText = sql.ToString();

        var hits = new List<RankedHit>();
        var rank = 0;
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            rank++;
            var noteId = new NoteId(reader.GetGuid(0));
            var content = reader.GetString(1);
            var distance = reader.GetDouble(2);
            var related = ((Guid[])reader.GetValue(3)).Select(g => new EntityId(g)).ToArray();
            hits.Add(new RankedHit(noteId, content, rank, distance, related, FromVector: true, FromBm25: false));
        }
        return hits;
    }

    private const string ImageCandidates = """
        FROM memory.image_embeddings ie
        JOIN memory.notes n ON n.id = ie.note_id AND ie.project_id = n.project_id
        WHERE n.superseded_at IS NULL
        """;

    internal static async Task<bool> HasImageCandidatesAsync(
        NpgsqlConnection conn, ProjectId project, SearchRequest request, CancellationToken ct)
    {
        // A missing optional table should not abort a caller's transaction.
        // Querying it and catching the error would leave PostgreSQL in a failed state.
        await using var probe = new NpgsqlCommand("SELECT to_regclass('memory.image_embeddings') IS NOT NULL", conn);
        if (await probe.ExecuteScalarAsync(ct).ConfigureAwait(false) is not true) return false;

        await using var cmd = new NpgsqlCommand { Connection = conn };
        var sql = new StringBuilder("SELECT EXISTS (SELECT 1 ").Append(ImageCandidates);
        SearchFilters.AppendFilters(sql, cmd, project, request);
        cmd.CommandText = sql.Append(')').ToString();
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is true;
    }

    private async Task<Pgvector.Vector?> EmbedImageQueryAsync(ProjectId project, SearchRequest request, CancellationToken ct)
    {
        if (imageEmbedderHolder.Embedder is not { } embedder) return null;
        var available = await db.WithSearchConnectionAsync(
            conn => HasImageCandidatesAsync(conn, project, request, ct), ct).ConfigureAwait(false);
        if (!available) return null;

        try
        {
            var vector = await embedder.EmbedTextAsync(request.Query, ct).ConfigureAwait(false);
            return new Pgvector.Vector(vector);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static async Task<List<RankedHit>> ImageVectorSearchAsync(
        NpgsqlConnection conn,
        ProjectId project,
        Pgvector.Vector? pgVec,
        SearchRequest request,
        int limit,
        CancellationToken ct)
    {
        if (pgVec is null) return [];
        var sql = new StringBuilder("""
            SELECT n.id,
                   n.content,
                   ie.embedding <=> @qvec AS distance,
                   COALESCE(
                     (SELECT array_agg(m.entity_id ORDER BY m.entity_id)
                      FROM memory.note_entity_mentions m
                      WHERE m.note_id = n.id AND m.project_id = n.project_id),
                     ARRAY[]::uuid[]) AS related_entity_ids
            """).Append(' ').Append(ImageCandidates);

        await using var cmd = new NpgsqlCommand { Connection = conn };
        cmd.Parameters.AddWithValue("qvec", pgVec);
        cmd.Parameters.AddWithValue("limit", limit);
        SearchFilters.AppendFilters(sql, cmd, project, request);
        sql.Append(" ORDER BY distance ASC, n.id LIMIT @limit");
        cmd.CommandText = sql.ToString();

        var hits = new List<RankedHit>();
        var rank = 0;
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            rank++;
            var noteId = new NoteId(reader.GetGuid(0));
            var content = reader.GetString(1);
            var distance = reader.GetDouble(2);
            var related = ((Guid[])reader.GetValue(3)).Select(g => new EntityId(g)).ToArray();
            hits.Add(new RankedHit(noteId, content, rank, distance, related, FromVector: false, FromBm25: false));
        }
        return hits;
    }

    internal static async Task<List<RankedHit>> FullTextSearchAsync(
        NpgsqlConnection conn,
        ProjectId project,
        SearchRequest request,
        int limit,
        CancellationToken ct)
    {
        var sql = new StringBuilder("""
            SELECT n.id,
                   n.content,
                   ts_rank(n.content_tsv, plainto_tsquery('simple', @qtext)) AS bm_rank,
                   COALESCE(
                     (SELECT array_agg(m.entity_id ORDER BY m.entity_id)
                      FROM memory.note_entity_mentions m
                      WHERE m.note_id = n.id AND m.project_id = n.project_id),
                     ARRAY[]::uuid[]) AS related_entity_ids
            FROM memory.notes n
            WHERE n.superseded_at IS NULL
              AND n.content_tsv @@ plainto_tsquery('simple', @qtext)
            """);

        await using var cmd = new NpgsqlCommand { Connection = conn };
        cmd.Parameters.AddWithValue("qtext", request.Query);
        cmd.Parameters.AddWithValue("limit", limit);
        SearchFilters.AppendFilters(sql, cmd, project, request);
        sql.Append(" ORDER BY bm_rank DESC, n.id LIMIT @limit");
        cmd.CommandText = sql.ToString();

        var hits = new List<RankedHit>();
        var rank = 0;
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            rank++;
            var noteId = new NoteId(reader.GetGuid(0));
            var content = reader.GetString(1);
            var bmRank = reader.GetFloat(2);
            var related = ((Guid[])reader.GetValue(3)).Select(g => new EntityId(g)).ToArray();
            hits.Add(new RankedHit(noteId, content, rank, 1.0 - bmRank, related, FromVector: false, FromBm25: true));
        }
        return hits;
    }

    // Fusion math (RRF + per-variant vector merge) lives in RrfFuser.cs so it
    // can be unit-tested in isolation. The pipeline only orchestrates IO.
}
