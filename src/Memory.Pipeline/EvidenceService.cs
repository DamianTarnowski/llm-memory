using Memory.Domain;
using Memory.Storage;
using Memory.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Memory.Pipeline;

public sealed record RecallRequest(string Query, int MaxBytes = EvidenceWindow.DefaultBytes,
    int MaxResults = 3, string Mode = "text");
public sealed record InvalidRecall(string Error);
public union RecallResult(EvidencePacket, InvalidRecall);
public sealed record QuoteCheck(Guid NoteId, int Start, string Text);
public sealed record QuoteVerdict(bool Verified);

/// <summary>One recall and verification path for the REST and MCP transports.</summary>
public sealed class EvidenceService(ISearchPipeline search, MemoryDbContext db, ITenantContext tenant)
{
    public static InvalidRecall? Validate(RecallRequest request) =>
        string.IsNullOrWhiteSpace(request.Query) || request.Query.Length > EvidenceWindow.MaxQueryLength
            ? new("query must contain 1–512 characters.")
        : request.MaxBytes is < EvidenceWindow.MinBytes or > EvidenceWindow.MaxBytes
            ? new("maxBytes must be between 256 and 32768.")
        : request.MaxResults is < 1 or > EvidenceWindow.MaxNotes
            ? new("maxResults must be between 1 and 10.")
        : request.Mode is not ("text" or "hybrid")
            ? new("mode must be text or hybrid.")
        : null;

    internal static SearchRequest ToSearch(RecallRequest request) =>
        new(request.Query, request.MaxResults, RouteOverride: request.Mode == "text"
            ? new QueryRoute(true, SearchMode.MemoryMedium, request.Query, QueryType: "full_text",
                MaxResults: request.MaxResults, UseVectorSearch: false, UseBm25Search: true,
                UseGraph: false, UseReranker: false, UseQueryExpansion: false, UseImageSearch: false)
            : null);

    public async Task<RecallResult> RecallAsync(RecallRequest request, CancellationToken ct = default)
    {
        var scope = tenant.Require();
        if (Validate(request) is { } problem) return problem;

        var result = await search.SearchAsync(ToSearch(request), ct);
        if (result.Abstain || result.Hits.Count == 0)
            return new EvidencePacket(result.Abstain && result.TotalCandidates > 0 ? "abstained" : "no_matches", 0, []);

        // Re-read once after ranking. A note may have been superseded during a remote rerank.
        var ids = result.Hits.Select(h => h.NoteId.Value).ToArray();
        var current = await db.Notes
            .FromSql($"SELECT * FROM memory.notes WHERE id = ANY({ids})")
            .AsNoTracking()
            .Where(n => n.Project == scope.Project && n.SupersededAt == null)
            .ToDictionaryAsync(n => n.Id, ct);
        var ranked = result.Hits.Where(h => current.ContainsKey(h.NoteId)).Select(h => current[h.NoteId]);
        return EvidenceWindow.Pack(scope.Project, ranked, request.Query, request.MaxBytes);
    }

    public async Task<QuoteVerdict> VerifyAsync(QuoteCheck check, CancellationToken ct = default)
    {
        var scope = tenant.Require();
        if (check.NoteId == Guid.Empty || check.Start < 0 ||
            string.IsNullOrWhiteSpace(check.Text) || check.Text.Length > EvidenceWindow.MaxBytes)
            return new(false);

        var id = new NoteId(check.NoteId);
        var note = await db.Notes.AsNoTracking()
            .SingleOrDefaultAsync(n => n.Id == id && n.Project == scope.Project && n.SupersededAt == null, ct);
        return new(EvidenceQuote.IsCurrent(note, scope.Project, check.Start, check.Text));
    }
}
