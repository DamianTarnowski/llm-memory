using Memory.Domain;
using Memory.Llm;
using Memory.Storage;
using Memory.Tenancy;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Memory.Pipeline.Search;

/// <summary>
/// HippoRAG-2-inspired graph-seeded retrieval. The flow:
/// 1. Ask the LLM what entities/concepts the query is about (small, cheap call).
/// 2. Resolve those names against the project's entity table.
/// 3. Run personalized PageRank over the (active-edge) graph, seeded uniformly at the
///    matched entities — this spreads relevance through 1+ hop neighborhoods.
/// 4. Score every note by sum of PPR mass on the entities it mentions.
/// 5. Return the top notes, sorted by that score.
/// The output joins the hybrid pipeline as one of four possible RRF streams.
/// </summary>
internal sealed class PprGraphRetriever(
    ITenantContext tenant,
    IGraphContext graph,
    ILlmGateway llm,
    IOptions<GraphRetrievalOptions> options,
    ILogger<PprGraphRetriever> logger) : IGraphRetriever
{
    private const string SystemPrompt = """
        You extract entity/concept hints from a user's search query so a knowledge graph
        retriever can seed PageRank at the right places. Return canonical names — short
        nouns or noun phrases, lowercase, hyphen-separated for multi-word names.

        Include the obvious people, projects, places, organizations, and the central
        concepts. Skip stopwords, verbs, generic terms ("things", "stuff"), and the user
        themselves. Up to 8 hints. If the query is too vague or has no specific entities,
        return an empty list.

        Return ONLY a JSON object: { "hints": ["name1", "name2"] }. Do not echo the schema.
        """;

    public async Task<IReadOnlyList<GraphRetrievalHit>> RetrieveAsync(
        NpgsqlConnection connection, SearchRequest request, IReadOnlyList<string> hints,
        int maxResults, CancellationToken ct)
    {
        var scope = tenant.Require();
        var opts = options.Value;
        var limit = Math.Min(maxResults, opts.MaxResults);
        if (limit < 1 || !opts.Enabled || string.IsNullOrWhiteSpace(request.Query))
        {
            return Array.Empty<GraphRetrievalHit>();
        }

        if (hints.Count == 0)
        {
            logger.LogDebug("Graph retriever: no entity hints extracted from query.");
            return Array.Empty<GraphRetrievalHit>();
        }

        // 2. Resolve hints -> EntityIds in this project (case-insensitive substring match).
        var allEntities = await graph.GetEntitiesAsync(scope.Project, limit: 5000, ct: ct).ConfigureAwait(false);
        var seedIds = ResolveSeeds(hints, allEntities, opts.MaxSeeds);
        if (seedIds.Count == 0)
        {
            logger.LogDebug("Graph retriever: hints {Hints} did not resolve to any entity in the project.", string.Join(", ", hints));
            return Array.Empty<GraphRetrievalHit>();
        }

        // 3. Build adjacency from active edges and run PPR.
        var edges = await graph.GetEdgesAsync(scope.Project, validAt: DateTimeOffset.UtcNow, ct: ct).ConfigureAwait(false);
        var allEntityIds = allEntities.Select(e => e.Id).ToList();
        var ppr = RunPpr(allEntityIds, edges, seedIds, opts.Iterations, opts.Alpha);

        // 4–5. Filter and score together so a match outside the requested
        // window can't displace an eligible note from the candidate list.
        var hits = await GraphNoteFilter.FindAsync(
            connection, scope.Project, request, ppr, limit, ct).ConfigureAwait(false);

        logger.LogDebug("Graph retriever produced {Count} hits from {SeedCount} seeds.", hits.Count, seedIds.Count);
        return hits;
    }

    public async Task<IReadOnlyList<string>> ExtractHintsAsync(string query, CancellationToken ct)
    {
        // Called before the retrieval connection is acquired.
        _ = tenant.Require();
        if (!options.Value.Enabled || options.Value.MaxResults < 1 || string.IsNullOrWhiteSpace(query))
            return [];

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, SystemPrompt),
            new(ChatRole.User, query),
        };
        var chatOptions = new ChatOptions();
        if (!string.IsNullOrEmpty(options.Value.QueryExtractorModel))
        {
            chatOptions.ModelId = options.Value.QueryExtractorModel;
        }

        try
        {
            var response = await llm.GetChatFor(MemoryOperations.Graph)
                .GetResponseAsync<HintResponse>(messages, options: chatOptions, cancellationToken: ct)
                .ConfigureAwait(false);
            return response.Result?.Hints?
                .Where(h => !string.IsNullOrWhiteSpace(h))
                .Select(h => h.Trim().ToLowerInvariant())
                .Distinct()
                .ToList() ?? new List<string>();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Query-entity extraction failed; graph retrieval will return no hits.");
            return new List<string>();
        }
    }

    private static List<EntityId> ResolveSeeds(IReadOnlyList<string> hints, IReadOnlyList<Entity> entities, int maxSeeds)
    {
        var seeds = new List<EntityId>();
        var seen = new HashSet<EntityId>();
        foreach (var hint in hints)
        {
            // exact match wins, then substring
            var match = entities.FirstOrDefault(e => string.Equals(e.Name, hint, StringComparison.OrdinalIgnoreCase))
                     ?? entities.FirstOrDefault(e => e.Name.Contains(hint, StringComparison.OrdinalIgnoreCase));
            if (match is not null && seen.Add(match.Id))
            {
                seeds.Add(match.Id);
                if (seeds.Count >= maxSeeds) break;
            }
        }
        return seeds;
    }

    /// <summary>
    /// Personalized PageRank by power iteration. Treats edges as undirected (each edge contributes
    /// to both directions). Numerically: p_{t+1} = (1-α)·M·p_t + α·s, where M is the row-stochastic
    /// adjacency, s is the seed distribution.
    /// </summary>
    private static Dictionary<EntityId, double> RunPpr(
        IReadOnlyList<EntityId> nodes,
        IReadOnlyList<Edge> edges,
        IReadOnlyList<EntityId> seeds,
        int iterations,
        double alpha)
    {
        if (nodes.Count == 0 || seeds.Count == 0) return new Dictionary<EntityId, double>();

        var index = new Dictionary<EntityId, int>(nodes.Count);
        for (var i = 0; i < nodes.Count; i++) index[nodes[i]] = i;

        var neighbors = new List<List<int>>(nodes.Count);
        for (var i = 0; i < nodes.Count; i++) neighbors.Add(new List<int>());
        foreach (var e in edges)
        {
            if (e.InvalidatedAt is not null) continue;
            if (!index.TryGetValue(e.From, out var a) || !index.TryGetValue(e.To, out var b)) continue;
            neighbors[a].Add(b);
            neighbors[b].Add(a);
        }

        var seedSet = new HashSet<int>();
        foreach (var s in seeds)
        {
            if (index.TryGetValue(s, out var i)) seedSet.Add(i);
        }
        if (seedSet.Count == 0) return new Dictionary<EntityId, double>();

        var seedMass = 1.0 / seedSet.Count;
        var p = new double[nodes.Count];
        foreach (var i in seedSet) p[i] = seedMass;

        var next = new double[nodes.Count];
        for (var t = 0; t < iterations; t++)
        {
            Array.Clear(next);
            for (var i = 0; i < nodes.Count; i++)
            {
                if (p[i] <= 0) continue;
                var deg = neighbors[i].Count;
                if (deg == 0)
                {
                    next[i] += p[i]; // dangling node — keep mass on self
                    continue;
                }
                var share = p[i] / deg;
                foreach (var j in neighbors[i]) next[j] += share;
            }
            for (var i = 0; i < nodes.Count; i++)
            {
                p[i] = (1.0 - alpha) * next[i] + (seedSet.Contains(i) ? alpha * seedMass : 0.0);
            }
        }

        var result = new Dictionary<EntityId, double>(nodes.Count);
        for (var i = 0; i < nodes.Count; i++)
        {
            if (p[i] > 0) result[nodes[i]] = p[i];
        }
        return result;
    }

    private sealed record HintResponse(List<string> Hints);
}
