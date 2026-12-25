using Memory.Domain;
using Npgsql;

namespace Memory.Pipeline.Search;

/// <summary>
/// HippoRAG-2-inspired retrieval: extract entity seeds from the query,
/// run personalized PageRank over the project's knowledge graph, then
/// score notes by aggregated PPR mass on their mentioned entities.
/// </summary>
internal interface IGraphRetriever
{
    Task<IReadOnlyList<string>> ExtractHintsAsync(string query, CancellationToken ct);

    Task<IReadOnlyList<GraphRetrievalHit>> RetrieveAsync(
        NpgsqlConnection connection, SearchRequest request, IReadOnlyList<string> hints,
        int maxResults, CancellationToken ct);
}

internal sealed record GraphRetrievalHit(NoteId NoteId, string Content, double Score, EntityId[] RelatedEntities);
