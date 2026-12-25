using System.Text;
using Memory.Domain;

namespace Memory.Api;

public sealed record ExportableNoteItem(
    Guid Id,
    string Content,
    string Kind,
    string MemoryType,
    IReadOnlyList<string> Tags,
    DateTimeOffset CreatedAt);

/// <summary>
/// Deterministic portable Markdown exporter for active (non-superseded) project memory notes.
/// </summary>
public static class NotesExporter
{
    public static string RenderMarkdown(
        IReadOnlyList<ExportableNoteItem> notes,
        DateTimeOffset exportedAtUtc,
        string? filterSummary = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("---");
        sb.AppendLine("source: LLM Memory (.NET 11)");
        sb.AppendLine($"exportedAtUtc: {exportedAtUtc:O}");
        sb.AppendLine($"activeNoteCount: {notes.Count}");
        if (!string.IsNullOrWhiteSpace(filterSummary))
            sb.AppendLine($"filter: {filterSummary}");
        sb.AppendLine("---");
        sb.AppendLine();
        sb.AppendLine("# LLM Memory — Active Notes Export");
        sb.AppendLine();

        if (notes.Count == 0)
        {
            sb.AppendLine("_No active notes in this project scope._");
            return sb.ToString();
        }

        foreach (var n in notes)
        {
            sb.AppendLine($"## [{n.CreatedAt:yyyy-MM-dd HH:mm} UTC] {n.Kind} ({n.MemoryType})");
            sb.AppendLine($"- **Note ID:** `{n.Id}`");
            if (n.Tags is { Count: > 0 })
                sb.AppendLine($"- **Tags:** {string.Join(", ", n.Tags.Select(t => $"`{t}`"))}");
            sb.AppendLine();
            sb.AppendLine(n.Content.Trim());
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine();
        }

        return sb.ToString();
    }
}

public sealed record ImportNoteItemDto(
    string? Content,
    string? Kind = null,
    string? MemoryType = null,
    string? ContextDescription = null,
    IReadOnlyList<string>? Tags = null,
    IReadOnlyList<string>? Keywords = null,
    DateTimeOffset? CreatedAt = null);

public sealed record ImportNotesRequest(IReadOnlyList<ImportNoteItemDto>? Notes);

public sealed record NotesImportPreparation(
    bool IsValid,
    string? Error,
    IReadOnlyList<Note> NotesToInsert,
    int SkippedDuplicateCount,
    int SecretsRedactedCount);

/// <summary>
/// Fail-closed portable JSON backup importer for active project memory notes.
/// Validates batch bounds and enum values, strips detected credentials via <see cref="SecretScanner"/>,
/// and deduplicates against both the existing active corpus and duplicate items within the same batch.
/// </summary>
public static class NotesImporter
{
    public const int MaxBatchSize = 200;
    public const int MaxContentLength = 32_000;

    public static NotesImportPreparation ValidateAndPrepare(
        ImportNotesRequest? request,
        ProjectId projectId,
        IReadOnlySet<string>? existingNormalizedContents,
        DateTimeOffset now)
    {
        if (request?.Notes is null || request.Notes.Count == 0)
            return new NotesImportPreparation(false, "notes array must contain at least 1 item", [], 0, 0);

        if (request.Notes.Count > MaxBatchSize)
            return new NotesImportPreparation(false, $"notes batch exceeds maximum of {MaxBatchSize} items", [], 0, 0);

        var seen = new HashSet<string>(existingNormalizedContents ?? (IReadOnlySet<string>)new HashSet<string>(), StringComparer.OrdinalIgnoreCase);
        var toInsert = new List<Note>(request.Notes.Count);
        var skippedDuplicates = 0;
        var totalRedactions = 0;

        for (var i = 0; i < request.Notes.Count; i++)
        {
            var item = request.Notes[i];
            if (item is null || string.IsNullOrWhiteSpace(item.Content))
                return new NotesImportPreparation(false, $"notes[{i}].content is required", [], 0, 0);

            if (item.Content.Length > MaxContentLength)
                return new NotesImportPreparation(false, $"notes[{i}].content exceeds {MaxContentLength} characters", [], 0, 0);

            var kind = NoteKind.General;
            if (!string.IsNullOrWhiteSpace(item.Kind))
            {
                var parsedKind = MemoryApiParsing.ParseNoteKind(item.Kind);
                if (parsedKind is null)
                    return new NotesImportPreparation(false, $"notes[{i}].kind has unknown value '{item.Kind}'", [], 0, 0);
                kind = parsedKind.Value;
            }

            var memType = MemoryType.Semantic;
            if (!string.IsNullOrWhiteSpace(item.MemoryType))
            {
                var parsedType = MemoryApiParsing.ParseMemoryType(item.MemoryType);
                if (parsedType is null)
                    return new NotesImportPreparation(false, $"notes[{i}].memoryType has unknown value '{item.MemoryType}'", [], 0, 0);
                memType = parsedType.Value;
            }

            var (redactedContent, contentFindings) = SecretScanner.Redact(item.Content.Trim());
            totalRedactions += contentFindings;

            var rawCtx = string.IsNullOrWhiteSpace(item.ContextDescription)
                ? "Imported via portable JSON snapshot"
                : item.ContextDescription.Trim();
            var (redactedCtx, ctxFindings) = SecretScanner.Redact(rawCtx);
            totalRedactions += ctxFindings;

            var normalizedKey = NormalizeForDedup(redactedContent);
            if (!seen.Add(normalizedKey))
            {
                skippedDuplicates++;
                continue;
            }

            var cleanTags = (item.Tags ?? [])
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(20)
                .ToList();

            var cleanKeywords = (item.Keywords ?? [])
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Select(k => k.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(20)
                .ToList();

            toInsert.Add(new Note
            {
                Id = NoteId.New(),
                Project = projectId,
                Content = redactedContent,
                ContextDescription = redactedCtx,
                Kind = kind,
                MemoryType = memType,
                Tags = cleanTags,
                Keywords = cleanKeywords,
                CreatedAt = item.CreatedAt ?? now,
            });
        }

        return new NotesImportPreparation(true, null, toInsert, skippedDuplicates, totalRedactions);
    }

    public static string NormalizeForDedup(string text) =>
        string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
