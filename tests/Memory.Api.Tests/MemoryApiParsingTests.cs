using Memory.Domain;

namespace Memory.Api.Tests;

public sealed class MemoryApiParsingTests
{
    [Theory]
    [InlineData("semantic", MemoryType.Semantic)]
    [InlineData("EPISODIC", MemoryType.Episodic)]
    [InlineData("procedural", MemoryType.Procedural)]
    [InlineData("preference", MemoryType.Preference)]
    [InlineData("document", MemoryType.Document)]
    [InlineData("reflection", MemoryType.Reflection)]
    public void ParseMemoryType_parses_valid_values_case_insensitively(string raw, MemoryType expected)
    {
        Assert.Equal(expected, MemoryApiParsing.ParseMemoryType(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("unknown_type")]
    [InlineData("99999")]
    [InlineData("Semantic,Preference")]
    public void ParseMemoryType_returns_null_for_empty_or_unknown_input(string? raw)
    {
        Assert.Null(MemoryApiParsing.ParseMemoryType(raw));
    }

    [Theory]
    [InlineData("decision", NoteKind.Decision)]
    [InlineData("LEARNING", NoteKind.Learning)]
    [InlineData("observation", NoteKind.Observation)]
    [InlineData("pattern", NoteKind.Pattern)]
    [InlineData("error", NoteKind.Error)]
    public void ParseNoteKind_parses_valid_values_and_rejects_unknown(string raw, NoteKind expected)
    {
        Assert.Equal(expected, MemoryApiParsing.ParseNoteKind(raw));
        Assert.Null(MemoryApiParsing.ParseNoteKind("nonexistent-kind"));
        Assert.Null(MemoryApiParsing.ParseNoteKind("42"));
    }

    [Fact]
    public void ParseMemoryTypes_deduplicates_filters_invalid_and_returns_null_when_none_valid()
    {
        Assert.Null(MemoryApiParsing.ParseMemoryTypes(null));
        Assert.Null(MemoryApiParsing.ParseMemoryTypes([]));
        Assert.Null(MemoryApiParsing.ParseMemoryTypes(["bogus", ""]));

        var parsed = MemoryApiParsing.ParseMemoryTypes(["semantic", "SEMANTIC", "bogus", "episodic"]);
        Assert.NotNull(parsed);
        Assert.Equal([MemoryType.Semantic, MemoryType.Episodic], parsed);
    }

    [Fact]
    public void NotesExporter_includes_optional_filter_frontmatter_and_handles_empty_corpus()
    {
        var now = new DateTimeOffset(2026, 11, 28, 3, 0, 0, TimeSpan.Zero);
        var emptyMd = Memory.Api.NotesExporter.RenderMarkdown([], now, "kind=Decision");
        Assert.Contains("filter: kind=Decision", emptyMd);
        Assert.Contains("No active notes", emptyMd);

        var item = new Memory.Api.ExportableNoteItem(Guid.NewGuid(), "Adopt .NET 11 GA.", "Decision", "Semantic", ["adr"], now);
        var md = Memory.Api.NotesExporter.RenderMarkdown([item], now, "kind=Decision, type=Semantic");
        Assert.Contains("filter: kind=Decision, type=Semantic", md);
        Assert.Contains("Adopt .NET 11 GA.", md);
    }

    [Fact]
    public void NotesImporter_fails_closed_on_invalid_batches_and_enums()
    {
        var project = ProjectId.New();
        var now = new DateTimeOffset(2026, 11, 29, 6, 30, 0, TimeSpan.Zero);

        Assert.False(Memory.Api.NotesImporter.ValidateAndPrepare(null, project, null, now).IsValid);
        Assert.False(Memory.Api.NotesImporter.ValidateAndPrepare(new Memory.Api.ImportNotesRequest([]), project, null, now).IsValid);
        Assert.False(Memory.Api.NotesImporter.ValidateAndPrepare(new Memory.Api.ImportNotesRequest([new("   ")]), project, null, now).IsValid);
        Assert.False(Memory.Api.NotesImporter.ValidateAndPrepare(new Memory.Api.ImportNotesRequest([new("Valid", Kind: "NotAKind")]), project, null, now).IsValid);
        Assert.False(Memory.Api.NotesImporter.ValidateAndPrepare(new Memory.Api.ImportNotesRequest([new("Valid", MemoryType: "NotAType")]), project, null, now).IsValid);

        var oversized = Enumerable.Range(0, Memory.Api.NotesImporter.MaxBatchSize + 1)
            .Select(i => new Memory.Api.ImportNoteItemDto($"Note {i}"))
            .ToArray();
        Assert.False(Memory.Api.NotesImporter.ValidateAndPrepare(new Memory.Api.ImportNotesRequest(oversized), project, null, now).IsValid);
    }

    [Fact]
    public void NotesImporter_redacts_secrets_and_deduplicates_existing_and_intrabatch_notes()
    {
        var project = ProjectId.New();
        var now = new DateTimeOffset(2026, 11, 29, 6, 30, 0, TimeSpan.Zero);
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Memory.Api.NotesImporter.NormalizeForDedup("Already stored decision."),
        };

        var req = new Memory.Api.ImportNotesRequest(
        [
            new("  Already   stored   decision. ", Kind: "Decision", MemoryType: "Semantic"),
            new("Use key sk-123456789012345678901234567890 for staging.", Kind: "Pattern", MemoryType: "Procedural", Tags: ["security", "SECURITY"]),
            new("Use key sk-123456789012345678901234567890 for staging.", Kind: "Pattern", MemoryType: "Procedural"),
        ]);

        var prep = Memory.Api.NotesImporter.ValidateAndPrepare(req, project, existing, now);
        Assert.True(prep.IsValid);
        Assert.Single(prep.NotesToInsert);
        Assert.Equal(2, prep.SkippedDuplicateCount);
        Assert.True(prep.SecretsRedactedCount >= 2);
        var note = prep.NotesToInsert[0];
        Assert.Equal(NoteKind.Pattern, note.Kind);
        Assert.Equal(MemoryType.Procedural, note.MemoryType);
        Assert.DoesNotContain("sk-123456789012345678901234567890", note.Content);
        Assert.Contains("[REDACTED:", note.Content);
        Assert.Single(note.Tags);
    }
}
