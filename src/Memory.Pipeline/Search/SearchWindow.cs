using Memory.Domain;

namespace Memory.Pipeline.Search;

/// <summary>Pack whole notes in rank order, subject to both requested limits.</summary>
internal static class SearchWindow
{
    // This is a content estimate plus a fixed allowance per note, not the
    // provider's exact input size or the byte count of the HTTP response.
    internal static int Estimate(string content) => 32 + (int)Math.Ceiling(content.Length / 3.8);

    public static SearchResult Select(
        IReadOnlyList<SearchHit> ranked, int candidates, SearchRequest request, AbstentionOptions abstention)
    {
        List<SearchHit> selected = [];
        var limit = request.MaxTokens.GetValueOrDefault();
        var used = 0;
        var omitted = 0;
        foreach (var hit in ranked)
        {
            if (selected.Count >= request.MaxResults) break;
            if (limit > 0)
            {
                var cost = Estimate(hit.Content);
                if (cost > limit - used)
                {
                    omitted++;
                    continue;
                }
                used += cost;
            }
            selected.Add(hit);
        }

        // If a large note was skipped, the confidence decision must apply
        // to the first note that would actually be sent to the caller.
        var reason = selected.Count == 0 && omitted > 0
            ? "No complete note fits the estimated token budget."
            : abstention.Enabled ? Reason(selected, candidates, abstention) : null;
        return new SearchResult(reason is null ? selected : [], candidates, reason is not null, reason)
        {
            Budget = limit > 0 ? new SearchBudget(limit, reason is null ? used : 0, omitted) : null
        };
    }

    private static string? Reason(
        List<SearchHit> selected, int candidates, AbstentionOptions options)
    {
        if (selected.Count == 0)
        {
            return candidates == 0
                ? "No candidates matched the query."
                : "No candidates remained after ranking and selection.";
        }

        var first = selected[0];
        if (first.Provenance?.RerankerScore is double score)
            return score < options.MinTopScore
                ? $"Top reranker score {score:F2} below confidence threshold {options.MinTopScore:F2}."
                : null;
        // A route may intentionally select a single channel. Its unreranked
        // score is not a calibrated confidence value.
        return null;
    }
}
