using Memory.Domain;

namespace Memory.Examples;

/// <summary>Fictional source notes shared by the CLI and the interactive browser demo.</summary>
public static class Harbor
{
    public const string Query = "night ferry";
    public const string CurrentLine = "The night ferry boards at Pier 12. Pier 4 is for freight only.";
    public const string PreviousLine = "The night ferry boards at Pier 4.";

    public static ProjectId Project { get; } = new(Guid.Parse("10000000-0000-4000-8000-000000000001"));

    public static Note Previous(bool corrected) => new()
    {
        Project = Project,
        Id = new(Guid.Parse("10000000-0000-4000-8000-000000000004")),
        Kind = NoteKind.Decision,
        CreatedAt = new DateTimeOffset(2026, 6, 2, 8, 0, 0, TimeSpan.Zero),
        SupersededAt = corrected ? Current.CreatedAt : null,
        Content = PreviousLine,
        ContextDescription = "Original sailing notice",
    };

    public static Note Current { get; } = new()
    {
        Project = Project,
        Id = new(Guid.Parse("10000000-0000-4000-8000-000000000012")),
        Kind = NoteKind.Decision,
        CreatedAt = new DateTimeOffset(2026, 6, 8, 17, 30, 0, TimeSpan.Zero),
        ContextDescription = "Harbor desk correction",
        Content = """
            Harbor office · Monday evening dispatch
            The harbor office will remain open until the last sailing. Passengers can collect printed tickets from the counter near the main entrance.
            Changes to the terminal layout take effect tonight. The departure board at the station will be updated before the evening service.
            The night ferry boards at Pier 12. Pier 4 is for freight only.
            The accessible entrance is on the east side of the terminal.
            Bicycles travel on the lower deck. Please arrive twenty minutes before the scheduled departure and follow the signs to the boarding lane.
            """.ReplaceLineEndings("\n"),
    };

    public static EvidencePacket Recall(bool corrected = true, int maxBytes = 320)
    {
        var old = Previous(corrected);
        return EvidenceWindow.Pack(Project, corrected ? [old, Current] : [old], Query, maxBytes);
    }
}
