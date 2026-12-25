namespace Memory.Web;

public sealed record SearchHitDto(Guid NoteId, string Content, double Score, Guid[] RelatedEntityIds, SearchProvenanceDto? Provenance);
public sealed record SearchProvenanceDto(
    bool FromVector,
    bool FromBm25,
    bool FromGraph,
    double VectorScore,
    double Bm25Score,
    double GraphScore,
    double? RerankerScore)
{
    public Memory.Domain.SearchFusion? Fusion { get; init; }
}
public sealed record SearchRouteTraceDto(
    string OriginalQuery,
    string StandaloneQuery,
    string Mode,
    string QueryType,
    bool ShouldSearch,
    List<string> QueryVariants,
    int MaxResults,
    bool UseVectorSearch,
    bool UseBm25Search,
    bool UseGraph,
    bool UseReranker,
    bool UseQueryExpansion,
    bool UseImageSearch,
    double VectorWeight,
    double Bm25Weight,
    double GraphWeight,
    double ImageWeight,
    string? RouterModel,
    double? Confidence,
    string? SkipReason,
    Dictionary<string, string>? BlobFilters);
public sealed record SearchResultDto(int TotalCandidates, List<SearchHitDto> Hits, bool Abstain = false, string? AbstainReason = null, SearchRouteTraceDto? Route = null)
{
    public Memory.Domain.SearchBudget? Budget { get; init; }
}
