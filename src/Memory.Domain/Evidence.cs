using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using System.Text.Json.Serialization;

namespace Memory.Domain;

/// <summary>A contiguous, verbatim range in a stored note. Offsets count UTF-16 code units.</summary>
public sealed record EvidenceQuote(
    Guid NoteId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? EpisodeId,
    int Start,
    int End,
    int NoteLength,
    string Text)
{
    public bool Partial => Start != 0 || End != NoteLength;

    public static bool IsCurrent(Note? note, ProjectId project, int start, string? text) =>
        note is { SupersededAt: null } && note.Project == project &&
        !string.IsNullOrWhiteSpace(text) && start >= 0 && start <= note.Content.Length - text.Length &&
        note.Content.AsSpan(start, text.Length).SequenceEqual(text);
}

/// <summary>The exact JSON payload returned by HTTP and as MCP text. Transport framing is separate.</summary>
public sealed record EvidencePacket(string Status, int Omitted, IReadOnlyList<EvidenceQuote> Items)
{
    internal static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    public byte[] ToUtf8() => JsonSerializer.SerializeToUtf8Bytes(this, Wire);
}

/// <summary>
/// Reserve the matching lines across the ranked list, then spend remaining space on neighbors.
/// An oversized line is omitted whole. A clipped sentence can reverse the meaning of a decision.
/// </summary>
public static partial class EvidenceWindow
{
    public const int MinBytes = 256;
    public const int MaxBytes = 32768;
    public const int DefaultBytes = 2048;
    public const int MaxNotes = 10;
    public const int MaxQueryLength = 512;

    public static EvidencePacket Pack(
        ProjectId project,
        IEnumerable<Note> rankedNotes,
        string query,
        int maxBytes = DefaultBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, MinBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxBytes, MaxBytes);
        var notes = rankedNotes
            .Where(n => n.Project == project && n.SupersededAt is null && !string.IsNullOrWhiteSpace(n.Content))
            .DistinctBy(n => n.Id)
            .ToArray();
        if (notes.Length == 0) return new("no_matches", 0, []);

        var phrase = query.Trim();
        var terms = Words().Matches(phrase).Select(m => m.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToArray();
        List<EvidenceQuote> selected = [];
        List<Note> sources = [];
        EvidencePacket Packet() => new("ok", notes.Length - selected.Count, selected);

        foreach (var note in notes.Take(MaxNotes))
        {
            // Reserve the exact JSON envelope and the comma before a subsequent item.
            var envelope = new EvidencePacket("ok", notes.Length - selected.Count - 1, selected);
            var remaining = maxBytes - envelope.ToUtf8().Length - (selected.Count == 0 ? 0 : 1);
            if (remaining <= 0) break;
            if (Focus(note, phrase, terms, remaining) is not { } focus) continue;
            selected.Add(focus);
            sources.Add(note);
        }
        if (selected.Count == 0) return new("budget_too_small", notes.Length, []);

        // One turn per note before any full-note upgrade. Keep blank separators in the range.
        for (var i = 0; i < selected.Count; i++)
        {
            var content = sources[i].Content;
            var quote = selected[i];
            var next = SkipBreak(content, quote.End);
            while (next < content.Length)
            {
                var end = LineEnd(content, next);
                if (!content.AsSpan(next, end - next).IsWhiteSpace())
                {
                    TryExpand(i, content, quote.Start, end);
                    break;
                }
                next = SkipBreak(content, end);
            }
        }
        for (var i = 0; i < selected.Count; i++)
        {
            var content = sources[i].Content;
            var quote = selected[i];
            for (var start = quote.Start; start > 0;)
            {
                var end = start - 1;
                if (end > 0 && content[end] == '\n' && content[end - 1] == '\r') end--;
                start = content.AsSpan(0, end).LastIndexOfAny('\r', '\n') + 1;
                if (content.AsSpan(start, end - start).IsWhiteSpace()) continue;
                TryExpand(i, content, start, quote.End);
                break;
            }
        }
        for (var i = 0; i < selected.Count; i++)
            if (selected[i].Partial) TryExpand(i, sources[i].Content, 0, sources[i].Content.Length);
        return Packet();

        void TryExpand(int index, string content, int start, int end)
        {
            if (end - start > maxBytes) return;
            var prior = selected[index];
            selected[index] = prior with { Start = start, End = end, Text = content[start..end] };
            if (Packet().ToUtf8().Length > maxBytes) selected[index] = prior;
        }
    }

    [GeneratedRegex(@"[\p{L}\p{M}\p{Nd}_]+")]
    private static partial Regex Words();

    private static EvidenceQuote? Focus(Note note, string phrase, string[] terms, int available)
    {
        var text = note.Content;
        EvidenceQuote? best = null;
        var high = 0;
        for (var start = 0; start < text.Length;)
        {
            var end = LineEnd(text, start);
            var line = text.AsSpan(start, end - start);
            var exact = phrase.Length > 0 && ContainsWhole(line, phrase);
            var score = exact ? terms.Length + 1 : 0;
            if (!exact)
                foreach (var term in terms)
                    if (ContainsWhole(line, term)) score++;

            // A long or heavily escaped match must not hide a later line that fits.
            if (score > high && Fit(start, end) is { } candidate)
            {
                if (exact) return candidate;
                high = score;
                best = candidate;
            }
            start = SkipBreak(text, end);
        }
        // When retrieval is semantic only, no individual line is known to support the query.
        return best ?? Fit(0, text.Length);

        EvidenceQuote? Fit(int start, int end)
        {
            if (end - start > available) return null;
            var quote = new EvidenceQuote(note.Id.Value, note.SourceEpisode?.Value, start, end,
                text.Length, text[start..end]);
            return JsonSerializer.SerializeToUtf8Bytes(quote, EvidencePacket.Wire).Length <= available ? quote : null;
        }
    }

    private static bool ContainsWhole(ReadOnlySpan<char> line, string term)
    {
        for (int cursor = 0; cursor <= line.Length - term.Length;)
        {
            var offset = line[cursor..].IndexOf(term, StringComparison.OrdinalIgnoreCase);
            if (offset < 0) return false;
            var start = cursor + offset;
            var end = start + term.Length;
            if ((start == 0 || !WordChar(line[start - 1]) || !WordChar(term[0])) &&
                (end == line.Length || !WordChar(line[end]) || !WordChar(term[^1]))) return true;
            cursor = start + 1;
        }
        return false;

        static bool WordChar(char c) => char.IsLetterOrDigit(c) || c == '_' ||
            char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark;
    }

    private static int LineEnd(string text, int start)
    {
        var offset = text.AsSpan(start).IndexOfAny('\r', '\n');
        return offset < 0 ? text.Length : start + offset;
    }

    private static int SkipBreak(string text, int index) =>
        index >= text.Length ? text.Length :
        text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n' ? index + 2 : index + 1;
}
