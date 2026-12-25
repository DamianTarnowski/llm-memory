using System.Text;
using Memory.Domain;
using Memory.Examples;

namespace Memory.Cli;

internal static class DemoCommand
{
    public static int Run(string[] args)
    {
        if (args is ["--compare"]) return Compare();
        if (args is not ([] or ["--json"]))
        {
            Console.Error.WriteLine("Usage: memory demo [--json | --compare]");
            return 2;
        }
        var packet = Harbor.Recall();
        var wire = packet.ToUtf8();
        if (args is ["--json"])
        {
            Console.Write(Encoding.UTF8.GetString(wire));
            return 0;
        }

        var before = Harbor.Recall(corrected: false).Items.Single();
        var now = packet.Items.Single();
        Console.WriteLine($"""
            LLM Memory / Harbor desk
            Local example with two fictional notes. No model or database.

            June 2    {before.Text}
            June 8    {Harbor.CurrentLine}

            recall_evidence("{Harbor.Query}", maxBytes: 320)
            {now.Text}

            Source    {now.NoteId}  [{now.Start}, {now.End})
            Payload   {wire.Length} / 320 UTF-8 bytes
            Old quote {Check(Harbor.Previous(true), before)}
            New quote {Check(Harbor.Current, now)}
            """);
        return 0;
    }

    private static string Check(Note note, EvidenceQuote quote) =>
        EvidenceQuote.IsCurrent(note, Harbor.Project, quote.Start, quote.Text) ? "verified" : "not current";

    private static int Compare()
    {
        Console.WriteLine("Recovery of the complete target line on fixed, synthetic notes");
        Console.WriteLine("Bytes   Prefix   Matched line   Gains   Losses   Both missed");
        foreach (var bytes in new[] { 256, 512, 1024 })
        {
            var result = EvidenceComparison.Run(bytes);
            Console.WriteLine($"{bytes,5}   {result.Prefix,2}/{result.Total}      {result.Focused,2}/{result.Total}       {result.Gains,3}     {result.Losses,3}         {result.Missed,3}");
        }
        return 0;
    }
}
