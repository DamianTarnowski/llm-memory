using Memory.Domain;

namespace Memory.Examples;

/// <summary>Compare packaging at a fixed rank. The gold target is never supplied to Pack.</summary>
public static class EvidenceComparison
{
    public sealed record Summary(int Total, int Prefix, int Focused, int Gains, int Losses, int Missed);
    private sealed record Case(string Query, string Gold, string Content);

    public static Summary Run(int maxBytes)
    {
        var cases = Cases();
        int prefix = 0, focused = 0, gains = 0, losses = 0, missed = 0;
        foreach (var sample in cases)
        {
            var note = new Note
            {
                Id = Harbor.Current.Id,
                Project = Harbor.Project,
                Content = sample.Content,
                ContextDescription = "Synthetic comparison",
                CreatedAt = DateTimeOffset.UnixEpoch,
            };
            var packet = EvidenceWindow.Pack(Harbor.Project, [note], sample.Query, maxBytes);
            var baseline = Prefix(note, maxBytes);
            var a = baseline.Contains(sample.Gold, StringComparison.Ordinal);
            var b = packet.Items.Any(i => i.Text.Contains(sample.Gold, StringComparison.Ordinal));
            if (a) prefix++;
            if (b) focused++;
            if (!a && b) gains++;
            if (a && !b) losses++;
            if (!a && !b) missed++;
        }
        return new(cases.Length, prefix, focused, gains, losses, missed);
    }

    // Give the prefix every complete line that fits, in the same JSON envelope.
    private static string Prefix(Note note, int maxBytes)
    {
        var content = note.Content;
        var best = "";
        foreach (var end in Enumerable.Range(1, content.Length).Where(i => i == content.Length || content[i] == '\n'))
        {
            var quote = new EvidenceQuote(note.Id.Value, null, 0, end, content.Length, content[..end]);
            if (new EvidencePacket("ok", 0, [quote]).ToUtf8().Length > maxBytes) break;
            best = quote.Text;
        }
        return best;
    }

    private static Case[] Cases()
    {
        const string target = Harbor.CurrentLine;
        const string query = Harbor.Query;
        const string repeated = "Night ferry timetable follows.";
        const string polish = "Nocny prom odpływa z przystani 12.";
        const string escaped = "Use \"Gate B\" for the night ferry. 🚢";
        var shortLog = "The morning staff checked the lights at the east entrance.\n";
        var medium = string.Concat(Enumerable.Repeat(shortLog, 5));
        var longLog = string.Concat(Enumerable.Repeat(shortLog, 18));
        var exception = "Do not board here unless the ticket says Pier 12.";
        return
        [
            new(query, target, target),
            new(query, target, target + "\n" + longLog),
            new(query, target, shortLog + target),
            new(query, target, medium + target),
            new(query, target, longLog + target),
            new(query, target, medium + target + "\n" + medium),
            new("nocny prom", polish, longLog + polish),
            new(query, escaped, medium + escaped),
            new("ferry night", target, longLog + target),
            new(query, target, repeated + "\n" + longLog + target),
            new("boarding", target, target + "\n" + longLog + "Boarding rules are available online."),
            new(query, exception, exception + "\n" + longLog + target),
        ];
    }
}
