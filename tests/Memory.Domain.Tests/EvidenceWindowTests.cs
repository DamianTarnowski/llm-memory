using System.Text.Json;

namespace Memory.Domain.Tests;

public sealed class EvidenceWindowTests
{
    private static readonly ProjectId Project = ProjectId.New();

    private static Note Source(string content, ProjectId? project = null, bool retired = false, NoteId? id = null) =>
        new()
        {
            Id = id ?? NoteId.New(),
            Project = project ?? Project,
            Content = content,
            ContextDescription = "",
            CreatedAt = DateTimeOffset.UnixEpoch,
            SupersededAt = retired ? DateTimeOffset.UnixEpoch.AddDays(1) : null,
        };

    [Fact]
    public void PrefersTheMatchingLineToALongPrefixAndLeavesOriginalOffsets()
    {
        const string target = "Night ferry leaves from pier 12, except on Sunday.";
        var note = Source(new string('a', 500) + "\r\n" + target + "\r\n" + new string('b', 500));
        var packet = EvidenceWindow.Pack(Project, [note], "night FERRY", 256);
        var item = Assert.Single(packet.Items);
        Assert.Equal("ok", packet.Status);
        Assert.Equal(target, item.Text);
        Assert.Equal(502, item.Start);
        Assert.Equal(target, note.Content[item.Start..item.End]);
        Assert.True(item.Partial);
        Assert.InRange(packet.ToUtf8().Length, 1, 256);
    }

    [Fact]
    public void WholeMatchWinsOverIsolatedTermsAndContextIsContiguous()
    {
        var note = Source("ferry schedule at night\r\n" + new string('z', 420) +
            "\r\nNight ferry sails at dusk.\r\nExcept in heavy fog.");
        var packet = EvidenceWindow.Pack(Project, [note], "night ferry", 300);
        var item = Assert.Single(packet.Items);
        Assert.Equal("Night ferry sails at dusk.\r\nExcept in heavy fog.", item.Text);
        Assert.Equal(item.Text, note.Content[item.Start..item.End]);
    }

    [Fact]
    public void ReservesMatchingLinesBeforeUsingSpaceForNeighbors()
    {
        var a = Source("ferry alpha\n" + new string('a', 170));
        var b = Source("ferry bravo\n" + new string('b', 170));
        var packet = EvidenceWindow.Pack(Project, [a, b], "ferry", 360);
        Assert.Equal(["ferry alpha", "ferry bravo"], packet.Items.Select(x => x.Text));
        Assert.Equal(0, packet.Omitted);
    }

    [Fact]
    public void FiltersRetiredAndOtherProjectNotesAndCollapsesRepeatedIds()
    {
        var current = Source("pier 12");
        var packet = EvidenceWindow.Pack(Project,
            [Source("pier 4", retired: true), Source("pier 8", ProjectId.New()), current, current], "pier");
        Assert.Equal(current.Id.Value, Assert.Single(packet.Items).NoteId);
        Assert.Equal(0, packet.Omitted);
        Assert.Equal("no_matches", EvidenceWindow.Pack(Project, [Source("closed", retired: true)], "closed").Status);
    }

    [Fact]
    public void DoesNotClipTheFirstClaimOrPretendAnUnrelatedLineIsEvidence()
    {
        var longLine = Source("pier " + new string('x', 450) + " unless cancelled");
        var semantic = Source("Short intro.\n" + new string('y', 450));
        var packet = EvidenceWindow.Pack(Project, [longLine, semantic], "pier", 256);
        Assert.Equal("budget_too_small", packet.Status);
        Assert.Equal(2, packet.Omitted);
        Assert.Empty(packet.Items);

        var fallback = EvidenceWindow.Pack(Project, [longLine, Source("pier 6")], "pier", 256);
        Assert.Equal("pier 6", Assert.Single(fallback.Items).Text);
        Assert.Equal(1, fallback.Omitted);
        Assert.False(Assert.Single(fallback.Items).Partial);
    }

    [Fact]
    public void EveryPacketFitsIncludingEscapesPunctuationAndNonBmpScalars()
    {
        var texts = new[]
        {
            "A\r\n🚢 Żółć \"pier\" 🌛\t\\\r\nLast stop.",
            "青い空\npier 𐐷 e\u0301\n<>&",
            new string('q', 400) + "\rpier 4\rreserved",
            "A\n\npier\n\nB", "\r\npier\n", "a\nb\nc", "\n \t",
        };
        var notes = texts.Select(t => Source(t)).ToArray();
        for (var bytes = 256; bytes <= 1500; bytes += 7)
        {
            var packet = EvidenceWindow.Pack(Project, notes, "pier", bytes);
            var wire = packet.ToUtf8();
            Assert.InRange(wire.Length, 1, bytes);
            var parsed = JsonSerializer.Deserialize<EvidencePacket>(wire, JsonSerializerOptions.Web)!;
            foreach (var item in parsed.Items)
            {
                var note = notes.Single(n => n.Id.Value == item.NoteId);
                Assert.Equal(note.Content[item.Start..item.End], item.Text);
                Assert.True(EvidenceQuote.IsCurrent(note, Project, item.Start, item.Text));
                Assert.Equal(note.Content.Length, item.NoteLength);
                Assert.DoesNotContain('\uFFFD', item.Text);
            }
        }
    }

    [Theory]
    [InlineData("category\n", "Go?", "Go is the supported language.")]
    [InlineData("consider all options\n", "ID", "ID must be supplied.")]
    [InlineData("timeouts\n", "Timeout?", "Timeout is 30 seconds.")]
    public void PrefersBoundedTermsEvenWhenTheQuestionContainsPunctuation(string preamble, string query, string fact)
    {
        var note = Source(preamble + new string('b', 500) + "\n" + fact);
        var item = Assert.Single(EvidenceWindow.Pack(Project, [note], query, 256).Items);
        Assert.Equal(fact, item.Text);
    }

    [Fact]
    public void LaterOccurrenceCanFitAfterOversizedOrHeavilyEscapedMatches()
    {
        var note = Source("ferry " + new string('a', 500) + "\nferry " + new string('<', 80) + "\nferry at noon");
        var item = Assert.Single(EvidenceWindow.Pack(Project, [note], "ferry", 256).Items);
        Assert.Equal("ferry at noon", item.Text);
    }

    [Fact]
    public void KeepsBlankSeparatorsWhenIncludingAnAdjacentException()
    {
        var note = Source(new string('x', 500) + "\nNight ferry\r\n \r\n\r\nExcept on Sunday.");
        var item = Assert.Single(EvidenceWindow.Pack(Project, [note], "night ferry", 256).Items);
        Assert.Equal("Night ferry\r\n \r\n\r\nExcept on Sunday.", item.Text);
    }

    [Fact]
    public void CountsNotesBeyondTheCapButNeverCountsRetiredNotes()
    {
        var notes = Enumerable.Range(1, 13).Select(i => Source($"pier {i}")).Append(Source("old", retired: true));
        var packet = EvidenceWindow.Pack(Project, notes, "pier", 8192);
        Assert.Equal(10, packet.Items.Count);
        Assert.Equal(3, packet.Omitted);
    }

    [Fact]
    public void ExactUtf8LimitIncludesEpisodeIdAndMetadata()
    {
        var note = new Note
        {
            Id = NoteId.New(),
            Project = Project,
            SourceEpisode = EpisodeId.New(),
            Content = "Nocny prom · " + new string('ż', 80),
            CreatedAt = DateTimeOffset.UnixEpoch,
            ContextDescription = "",
        };
        var bytes = EvidenceWindow.Pack(Project, [note], "prom").ToUtf8().Length;
        var exact = EvidenceWindow.Pack(Project, [note], "prom", bytes);
        Assert.Equal(bytes, exact.ToUtf8().Length);
        Assert.Equal(note.SourceEpisode.Value.Value, Assert.Single(exact.Items).EpisodeId);
        Assert.Empty(EvidenceWindow.Pack(Project, [note], "prom", bytes - 1).Items);
        Assert.Contains("Nocny prom · ż", System.Text.Encoding.UTF8.GetString(exact.ToUtf8()));
    }

    [Fact]
    public void QuoteCheckRejectsStaleWrongScopeAndNonExactTextWithoutThrowingOnLargeOffset()
    {
        var note = Source("🌊 pier 12");
        Assert.True(EvidenceQuote.IsCurrent(note, Project, 3, "pier 12"));
        Assert.False(EvidenceQuote.IsCurrent(note, Project, 3, "Pier 12"));
        Assert.False(EvidenceQuote.IsCurrent(note, Project, 2, "pier 12"));
        Assert.False(EvidenceQuote.IsCurrent(note, Project, -1, "x"));
        Assert.False(EvidenceQuote.IsCurrent(note, Project, int.MaxValue, "x"));
        Assert.False(EvidenceQuote.IsCurrent(note, ProjectId.New(), 3, "pier 12"));
        Assert.False(EvidenceQuote.IsCurrent(Source(note.Content, retired: true), Project, 3, "pier 12"));
        Assert.False(EvidenceQuote.IsCurrent(null, Project, 0, "missing"));
        Assert.False(EvidenceQuote.IsCurrent(note, Project, 0, ""));
    }
}
