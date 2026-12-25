using Memory.Domain;

namespace Memory.Pipeline.Search;

/// <summary>
/// Combine ranked lists by note, including the per-query-variant merge that
/// runs before the four-way fusion. Only the best rank within a list counts.
/// </summary>
internal static class RrfFuser
{
    public static List<SearchHit> Fuse(
        List<RankedHit> vector,
        List<RankedHit> bm25,
        List<RankedHit> graph,
        List<RankedHit> image,
        int k) =>
        Fuse(vector, bm25, graph, image, k, RetrievalWeights.Default);

    public static List<SearchHit> Fuse(
        List<RankedHit> vector,
        List<RankedHit> bm25,
        List<RankedHit> graph,
        List<RankedHit> image,
        int k,
        RetrievalWeights weights)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(k);
        weights = new RetrievalWeights(
            QueryRoute.ClampWeight(weights.Vector), QueryRoute.ClampWeight(weights.Bm25),
            QueryRoute.ClampWeight(weights.Graph), QueryRoute.ClampWeight(weights.Image));
        var pool = new Dictionary<NoteId, FusedHit>();
        Add(pool, vector, weights.Vector, static (hit, rank) => hit.TextVector = Best(hit.TextVector, rank));
        Add(pool, bm25, weights.Bm25, static (hit, rank) => hit.FullText = Best(hit.FullText, rank));
        Add(pool, graph, weights.Graph, static (hit, rank) => hit.Graph = Best(hit.Graph, rank));
        Add(pool, image, weights.Image, static (hit, rank) => hit.Image = Best(hit.Image, rank));

        return pool.Values
            .Select(hit => hit.ToSearchHit(k, weights))
            .OrderByDescending(hit => hit.Score)
            .ThenBy(hit => hit.NoteId.Value)
            .ToList();
    }

    private static int Best(int? current, int rank) => Math.Min(current ?? int.MaxValue, rank);

    private static void Add(
        Dictionary<NoteId, FusedHit> pool, List<RankedHit> hits,
        double weight, Action<FusedHit, int> contribute)
    {
        if (weight <= 0) return;
        foreach (var hit in hits)
        {
            if (hit.Rank <= 0) continue;
            if (!pool.TryGetValue(hit.NoteId, out var entry))
                pool.Add(hit.NoteId, entry = new FusedHit(hit));
            if (entry.Related.Length == 0 && hit.Related.Length != 0)
                entry.Related = hit.Related;
            contribute(entry, hit.Rank);
        }
    }

    /// <summary>
    /// Each query variant can contribute once to a note. The merged stream
    /// gets its own rank before it competes with full text, graph and images.
    /// </summary>
    public static List<RankedHit> MergeVectorStreams(List<List<RankedHit>> perVariant, int k)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(k);
        if (perVariant.Count == 0) return [];
        if (perVariant.Count == 1 && HasDenseRanks(perVariant[0])) return perVariant[0];

        // A variable number of variants can contribute. Keep extra decimal
        // precision until the final conversion so 3/105 and 2/70 compare equal.
        var pool = new Dictionary<NoteId, (RankedHit Sample, decimal Score)>();
        var best = new Dictionary<NoteId, RankedHit>();
        foreach (var list in perVariant)
        {
            best.Clear();
            foreach (var hit in list)
            {
                if (hit.Rank > 0 && (!best.TryGetValue(hit.NoteId, out var current) || hit.Rank < current.Rank))
                    best[hit.NoteId] = hit;
            }

            foreach (var hit in best.Values)
            {
                var contribution = 1m / ((long)k + hit.Rank);
                pool[hit.NoteId] = pool.TryGetValue(hit.NoteId, out var previous)
                    ? (previous.Sample, previous.Score + contribution)
                    : (hit, contribution);
            }
        }

        return pool.Values
            .OrderByDescending(item => (double)item.Score)
            .ThenBy(item => item.Sample.NoteId.Value)
            .Select((item, index) => item.Sample with { Rank = index + 1 })
            .ToList();
    }

    private static bool HasDenseRanks(List<RankedHit> hits)
    {
        HashSet<NoteId> seen = [];
        for (var index = 0; index < hits.Count; index++)
        {
            if (hits[index].Rank != index + 1 || !seen.Add(hits[index].NoteId))
                return false;
        }
        return true;
    }

    private sealed class FusedHit(RankedHit first)
    {
        public EntityId[] Related { get; set; } = first.Related;
        public int? TextVector { get; set; }
        public int? FullText { get; set; }
        public int? Graph { get; set; }
        public int? Image { get; set; }

        public SearchHit ToSearchHit(int k, RetrievalWeights weights)
        {
            var votes = new SearchFusion(k, TextVector, FullText, Graph, Image,
                weights.Vector, weights.Bm25, weights.Graph, weights.Image);
            // Older clients expose a single vector badge and the larger of
            // the two embedding contributions. Keep those fields intact.
            var provenance = new SearchHitProvenance(
                FromVector: TextVector.HasValue || Image.HasValue,
                FromBm25: FullText.HasValue,
                FromGraph: Graph.HasValue,
                VectorScore: Math.Max(votes.Contribution(TextVector, weights.Vector), votes.Contribution(Image, weights.Image)),
                Bm25Score: votes.Contribution(FullText, weights.Bm25),
                GraphScore: votes.Contribution(Graph, weights.Graph),
                RerankerScore: null) { Fusion = votes };
            return new SearchHit(first.NoteId, first.Content, votes.Score, Related, provenance);
        }
    }
}

/// <summary>One note's position within one retrieval list (1 = best).</summary>
internal sealed record RankedHit(
    NoteId NoteId,
    string Content,
    int Rank,
    double Distance,
    EntityId[] Related,
    bool FromVector,
    bool FromBm25);

internal sealed record RetrievalWeights(double Vector, double Bm25, double Graph, double Image)
{
    public static RetrievalWeights Default { get; } = new(1.0, 1.0, 1.0, 1.0);
}
