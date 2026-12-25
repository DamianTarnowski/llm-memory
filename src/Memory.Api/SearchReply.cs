using Memory.Domain;
using Memory.Pipeline;

namespace Memory.Api;

/// <summary>HTTP clients receive primitive note and entity IDs, not domain wrappers.</summary>
internal sealed record SearchReply(
    int TotalCandidates,
    bool Abstain,
    string? AbstainReason,
    SearchRouteTrace? Route,
    SearchBudget? Budget,
    SearchReply.Hit[] Hits)
{
    internal sealed record Hit(
        Guid NoteId, string Content, double Score, Guid[] RelatedEntityIds, SearchHitProvenance? Provenance);

    internal static SearchReply From(SearchResult result) => new(
        result.TotalCandidates, result.Abstain, result.AbstainReason, result.Route, result.Budget,
        result.Abstain ? [] : [.. result.Hits.Select(hit => new Hit(
            hit.NoteId.Value, hit.Content, hit.Score, [.. hit.RelatedEntities.Select(id => id.Value)], hit.Provenance))]);
}
