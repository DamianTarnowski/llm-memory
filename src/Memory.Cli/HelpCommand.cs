namespace Memory.Cli;

internal static class HelpCommand
{
    public static void Print()
    {
        Console.WriteLine(
            """
            memory — LLM Memory CLI

            Commands:
              demo       Run the offline example [--json | --compare].
              init       Seed a fresh organization / user / project tenant scope into a clean database
                            and emit the matching Tenant config block for Memory.Mcp.Stdio.
              api-key    Manage Memory.Api bearer-token API keys (create/list/revoke).
              backup     Dump or restore relational memory, download and verify project ZIPs.
              chat       Conversational REPL against the search pipeline.
              tenants    Schema-per-org foundation: provision / list / drop tenant schemas.
              eval       Retrieval evaluation harness: gen-queries + run (Recall@K + MRR).
              md         Markdown round-trip: export notes / import folder of .md files.
              skills     Skill library ops: sync published skills to agent skill dirs
                            (~/.claude/skills + ~/.agents/skills), init-dirs, list.
              hygiene    Audit active/superseded/stale notes and duplicate relations
                            (supports --json, --older-than-days, --fail-on-stale for CI).

            Examples:
              memory init \
                --connection-string "Host=localhost;Database=llm_memory;Username=postgres" \
                --org "MyOrg" \
                --user-email "me@example.com" \
                --user-name "Me" \
                --project "default" \
                --embedding-model "text-embedding-3-large"

            Defaults are applied when flags are omitted. The connection string falls back to env var MEMORY_CONNSTR.
            """);
    }

    public static int Unknown(string command)
    {
        Console.Error.WriteLine($"Unknown command '{command}'. Run 'memory help' for usage.");
        return 64;
    }
}
