using System.Net.Http.Json;
using Memory.Domain;

namespace Memory.Web;

public sealed class ApiClient(HttpClient http)
{
    public async Task ValidateKeyAsync(string key, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/notes?limit=1");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
    }

    public Task<SkillReview?> GetSkillReviewAsync(CancellationToken ct = default) =>
        http.GetFromJsonAsync<SkillReview>("api/skill-automation/", ct);

    public async Task SetSkillModeAsync(string mode, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync("api/skill-automation/mode", new { mode }, ct);
        response.EnsureSuccessStatusCode();
    }

    public async Task ChangeSkillAsync(Guid id, bool undo, CancellationToken ct = default)
    {
        using var response = await http.PostAsync($"api/skill-automation/{id}/{(undo ? "undo" : "apply")}", null, ct);
        response.EnsureSuccessStatusCode();
    }

    public async Task<EvidencePacket> RecallAsync(string query, int maxBytes, string mode, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/recall", new { query, maxBytes, mode }, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<EvidencePacket>(ct) ??
            throw new InvalidDataException("Missing evidence payload.");
    }

    public async Task<bool> VerifyQuoteAsync(EvidenceQuote quote, CancellationToken ct = default)
    {
        var proof = new { quote.NoteId, quote.Start, quote.Text };
        using var response = await http.PostAsJsonAsync("api/recall/verify", proof, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<QuoteVerification>(ct))?.Verified == true;
    }

    public Task<NoteDto?> GetNoteAsync(Guid id, CancellationToken ct = default) =>
        http.GetFromJsonAsync<NoteDto>($"api/notes/{id}", ct);

    private sealed record QuoteVerification(bool Verified);

    public async Task<List<EpisodeDto>> ListEpisodesAsync(int limit = 50, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<EpisodeDto>>($"api/episodes?limit={limit}", ct) ?? new();

    public async Task<List<NoteDto>> ListNotesAsync(int limit = 50, bool includeSuperseded = false, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<NoteDto>>($"api/notes?limit={limit}&includeSuperseded={includeSuperseded.ToString().ToLowerInvariant()}", ct) ?? new();

    public async Task<bool> DeleteNoteAsync(Guid id, CancellationToken ct = default)
    {
        var response = await http.DeleteAsync($"api/notes/{id}", ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<ImportNotesResultDto?> ImportNoteAsync(
        string content,
        string kind = "General",
        string memoryType = "Semantic",
        IReadOnlyList<string>? tags = null,
        string? contextDescription = null,
        CancellationToken ct = default)
    {
        var payload = new
        {
            notes = new[]
            {
                new
                {
                    content,
                    kind,
                    memoryType,
                    tags = tags ?? Array.Empty<string>(),
                    contextDescription = contextDescription ?? "Added via Memory.Web",
                },
            },
        };
        var response = await http.PostAsJsonAsync("api/notes/import", payload, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ImportNotesResultDto>(cancellationToken: ct);
    }

    public async Task<MemoryHygieneDto?> GetHygieneAsync(int limit = 20, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<MemoryHygieneDto>($"api/hygiene?limit={limit}", ct);

    public async Task<HygieneSummaryDto?> GetHygieneSummaryAsync(int olderThanDays = 90, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<HygieneSummaryDto>($"api/hygiene/summary?olderThanDays={olderThanDays}", ct);

    public async Task<StaleNotesDto?> GetStaleNotesAsync(int olderThanDays = 90, int limit = 20, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<StaleNotesDto>($"api/notes/stale?olderThanDays={olderThanDays}&limit={limit}", ct);

    public async Task<string> ExportNotesMarkdownAsync(string? kind = null, CancellationToken ct = default)
    {
        var url = string.IsNullOrWhiteSpace(kind)
            ? "api/notes/export?format=markdown"
            : $"api/notes/export?format=markdown&kind={Uri.EscapeDataString(kind)}";
        return await http.GetStringAsync(url, ct);
    }

    public async Task<byte[]> DownloadBackupZipAsync(CancellationToken ct = default)
    {
        var response = await http.GetAsync("api/backup/download", ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task<BackupVerifyDto?> VerifyBackupZipAsync(byte[] zipBytes, CancellationToken ct = default)
    {
        using var content = new ByteArrayContent(zipBytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/zip");
        var response = await http.PostAsync("api/backup/verify", content, ct);
        return await response.Content.ReadFromJsonAsync<BackupVerifyDto>(cancellationToken: ct);
    }

    public async Task<List<ReflectionDto>> ListReflectionsAsync(int limit = 20, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<ReflectionDto>>($"api/reflections?limit={limit}", ct) ?? new();

    public async Task<List<EntityDto>> ListEntitiesAsync(string? name = null, int limit = 50, CancellationToken ct = default)
    {
        var url = string.IsNullOrEmpty(name)
            ? $"api/entities?limit={limit}"
            : $"api/entities?limit={limit}&name={Uri.EscapeDataString(name)}";
        return await http.GetFromJsonAsync<List<EntityDto>>(url, ct) ?? new();
    }

    public async Task<SearchResultDto?> SearchAsync(
        string query,
        int maxResults = 10,
        IReadOnlyList<string>? tags = null,
        DateTimeOffset? since = null,
        DateTimeOffset? until = null,
        IReadOnlyList<string>? kinds = null,
        IReadOnlyList<string>? memoryTypes = null,
        CancellationToken ct = default)
    {
        var body = new
        {
            query,
            maxResults,
            tags,
            since,
            until,
            kinds,
            memoryTypes,
        };
        var response = await http.PostAsJsonAsync("api/search", body, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<SearchResultDto>(cancellationToken: ct);
    }

    public async Task<List<EdgeDto>> ListEdgesAsync(int limit = 200, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<EdgeDto>>($"api/edges?limit={limit}", ct) ?? new();

    // ----- /secrets (OpenBao admin) -----
    public async Task<SecretsStatusDto?> GetSecretsStatusAsync(CancellationToken ct = default) =>
        await http.GetFromJsonAsync<SecretsStatusDto>("api/secrets/status", ct);

    public async Task<List<string>> ListSecretPathsAsync(string? folder = null, CancellationToken ct = default)
    {
        var url = string.IsNullOrEmpty(folder) ? "api/secrets/paths" : $"api/secrets/paths?folder={Uri.EscapeDataString(folder)}";
        var response = await http.GetFromJsonAsync<SecretPathsDto>(url, ct);
        return response?.Paths?.ToList() ?? new();
    }

    public async Task<SecretDataDto?> GetSecretDataAsync(string path, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<SecretDataDto>($"api/secrets/data?path={Uri.EscapeDataString(path)}", ct);

    public async Task<bool> WriteSecretDataAsync(string path, Dictionary<string, string> keys, CancellationToken ct = default)
    {
        var response = await http.PutAsJsonAsync("api/secrets/data", new { path, keys }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteSecretPathAsync(string path, CancellationToken ct = default)
    {
        var response = await http.DeleteAsync($"api/secrets/data?path={Uri.EscapeDataString(path)}", ct);
        return response.IsSuccessStatusCode;
    }
}

public sealed record EpisodeDto(Guid Id, string Source, string Content, DateTimeOffset IngestedAt, DateTimeOffset? OccurredAt);
public sealed record NoteDto(Guid Id, string Content, string ContextDescription, List<string> Keywords, List<string> Tags, string Kind, string MemoryType, DateTimeOffset CreatedAt, DateTimeOffset? SupersededAt = null);
public sealed record ImportNotesResultDto(int ImportedCount, int SkippedDuplicateCount, int SecretsRedactedCount, Guid[] ImportedIds);
public sealed record HygieneNoteDto(string Id, string Content, string Kind, string MemoryType, string CreatedAt, string SupersededAt);
public sealed record HygieneRelationDto(string NoteId, string RelatedNoteId, string RelationType, double Confidence, string? Description, string CreatedAt);
public sealed record HygieneReflectionDto(string Id, string Scope, string GeneratedAt, string SummaryPreview);
public sealed record MemoryHygieneDto(List<HygieneNoteDto> SupersededNotes, List<HygieneRelationDto> DuplicateRelations, List<HygieneReflectionDto> OldReflections);
public sealed record HygieneSummaryDto(string Status, bool HasData, int OlderThanDays, int ActiveCount, int SupersededCount, int StaleCount, double? StaleRatioPercent, int UntaggedActiveCount, double? UntaggedRatioPercent, int DuplicateRelationCount, int ReflectionCount, List<string> Warnings);
public sealed record StaleNoteDto(Guid Id, string Content, string Kind, List<string> Tags, DateTimeOffset CreatedAt);
public sealed record StaleNotesDto(bool HasData, int OlderThanDays, DateTimeOffset CutoffUtc, int TotalActiveCount, int StaleCount, double? StaleRatioPercent, List<StaleNoteDto> Items);
public sealed record ReflectionDto(Guid Id, string Scope, string Summary, DateTimeOffset GeneratedAt, string GeneratorModel);
public sealed record EntityDto(Guid Id, string Name, string Kind, Dictionary<string, string> Attributes, DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt);
public sealed record SearchHitDto(Guid NoteId, string Content, double Score, Guid[] RelatedEntityIds, SearchProvenanceDto? Provenance);
public sealed record SearchProvenanceDto(
    bool FromVector,
    bool FromBm25,
    bool FromGraph,
    double VectorScore,
    double Bm25Score,
    double GraphScore,
    double? RerankerScore);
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
public sealed record SearchResultDto(int TotalCandidates, List<SearchHitDto> Hits, bool Abstain = false, string? AbstainReason = null, SearchRouteTraceDto? Route = null);
public sealed record EdgeDto(Guid Id, Guid From, Guid To, string Relation, DateTimeOffset RecordedAt, DateTimeOffset? InvalidatedAt);
public sealed record SecretsStatusDto(bool Configured, string Address, string Mount);
public sealed record SecretPathsDto(string[] Paths);
public sealed record SecretDataDto(string Path, Dictionary<string, string> Keys, int Version, DateTimeOffset? CreatedAt);
public sealed record BackupVerifyDto(string Status, bool IsValid, int SchemaVersion, int VerifiedFileCount, int TotalNotes, int ActiveNotes, DateTimeOffset? GeneratedAt, List<string> Errors);
