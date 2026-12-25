using System.Text.Json;
using Memory.Domain;
using Npgsql;

namespace Memory.Cli;

internal static class HygieneCommand
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length > 0 && args[0] is "help" or "--help" or "-h")
        {
            PrintHelp();
            return 0;
        }

        var (connStr, opts, flags) = ParseArgs(args);
        if (string.IsNullOrWhiteSpace(connStr))
            return Fail("Connection string required (--connection-string or MEMORY_CONNSTR).");

        var olderThanDays = 90;
        if (opts.TryGetValue("--older-than-days", out var daysStr))
        {
            if (!int.TryParse(daysStr, out olderThanDays)
                || olderThanDays < NoteHygieneEvaluator.MinOlderThanDays
                || olderThanDays > NoteHygieneEvaluator.MaxOlderThanDays)
            {
                return Fail($"--older-than-days must be an integer between {NoteHygieneEvaluator.MinOlderThanDays} and {NoteHygieneEvaluator.MaxOlderThanDays}.");
            }
        }

        var limit = 20;
        if (opts.TryGetValue("--limit", out var limStr))
        {
            if (!int.TryParse(limStr, out limit) || limit < 1 || limit > 100)
                return Fail("--limit must be an integer between 1 and 100.");
        }

        Guid? orgId = null;
        if (opts.TryGetValue("--org", out var orgStr))
        {
            if (!Guid.TryParse(orgStr, out var parsedOrg))
                return Fail("--org must be a valid UUID.");
            orgId = parsedOrg;
        }

        Guid? projectId = null;
        if (opts.TryGetValue("--project", out var projStr))
        {
            if (!Guid.TryParse(projStr, out var parsedProj))
                return Fail("--project must be a valid UUID.");
            projectId = parsedProj;
        }

        var asJson = flags.Contains("--json");
        var failOnStale = flags.Contains("--fail-on-stale");

        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);

        if (orgId.HasValue || projectId.HasValue)
        {
            await using var rlsCmd = conn.CreateCommand();
            var stmts = new List<string>();
            if (orgId.HasValue) stmts.Add($"SET app.organization_id = '{orgId.Value:D}';");
            if (projectId.HasValue) stmts.Add($"SET app.project_id = '{projectId.Value:D}';");
            rlsCmd.CommandText = string.Join(" ", stmts);
            await rlsCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var cutoff = DateTimeOffset.UtcNow.AddDays(-olderThanDays);

        int activeCount, supersededCount, staleCount, untaggedActiveCount, dupRelationsCount, reflectionsCount;
        await using (var summaryCmd = conn.CreateCommand())
        {
            summaryCmd.CommandText = """
                SELECT
                  COUNT(*) FILTER (WHERE superseded_at IS NULL) AS active_count,
                  COUNT(*) FILTER (WHERE superseded_at IS NOT NULL) AS superseded_count,
                  COUNT(*) FILTER (WHERE superseded_at IS NULL AND created_at < @cutoff) AS stale_count,
                  COUNT(*) FILTER (WHERE superseded_at IS NULL AND (tags IS NULL OR cardinality(tags) = 0)) AS untagged_active_count
                FROM memory.notes
                WHERE (@project IS NULL OR project_id = @project);
                """;
            summaryCmd.Parameters.AddWithValue("cutoff", cutoff);
            summaryCmd.Parameters.Add(new NpgsqlParameter("project", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)projectId ?? DBNull.Value });
            await using var reader = await summaryCmd.ExecuteReaderAsync().ConfigureAwait(false);
            await reader.ReadAsync().ConfigureAwait(false);
            activeCount = reader.GetInt32(0);
            supersededCount = reader.GetInt32(1);
            staleCount = reader.GetInt32(2);
            untaggedActiveCount = reader.GetInt32(3);
        }

        await using (var relCmd = conn.CreateCommand())
        {
            relCmd.CommandText = """
                SELECT COUNT(*)
                FROM memory.note_relations
                WHERE (@project IS NULL OR project_id = @project)
                  AND lower(relation_type) IN ('duplicate', 'superseded-by', 'contradicts');
                """;
            relCmd.Parameters.Add(new NpgsqlParameter("project", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)projectId ?? DBNull.Value });
            dupRelationsCount = Convert.ToInt32(await relCmd.ExecuteScalarAsync().ConfigureAwait(false));
        }

        await using (var refCmd = conn.CreateCommand())
        {
            refCmd.CommandText = """
                SELECT COUNT(*)
                FROM memory.reflections
                WHERE (@project IS NULL OR project_id = @project);
                """;
            refCmd.Parameters.Add(new NpgsqlParameter("project", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)projectId ?? DBNull.Value });
            reflectionsCount = Convert.ToInt32(await refCmd.ExecuteScalarAsync().ConfigureAwait(false));
        }

        var stalePreview = new List<StaleNotePreview>();
        if (staleCount > 0)
        {
            await using var staleCmd = conn.CreateCommand();
            staleCmd.CommandText = """
                SELECT id, created_at, left(content, 120)
                FROM memory.notes
                WHERE superseded_at IS NULL
                  AND created_at < @cutoff
                  AND (@project IS NULL OR project_id = @project)
                ORDER BY created_at ASC
                LIMIT @limit;
                """;
            staleCmd.Parameters.AddWithValue("cutoff", cutoff);
            staleCmd.Parameters.Add(new NpgsqlParameter("project", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)projectId ?? DBNull.Value });
            staleCmd.Parameters.AddWithValue("limit", limit);
            await using var reader = await staleCmd.ExecuteReaderAsync().ConfigureAwait(false);
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                stalePreview.Add(new StaleNotePreview(
                    reader.GetGuid(0),
                    reader.GetFieldValue<DateTimeOffset>(1),
                    reader.GetString(2)));
            }
        }

        var metrics = new HygieneMetrics(
            activeCount,
            supersededCount,
            staleCount,
            untaggedActiveCount,
            dupRelationsCount,
            reflectionsCount,
            olderThanDays);
        var assessment = NoteHygieneEvaluator.Evaluate(metrics);

        if (asJson)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                status = assessment.Status.ToString(),
                hasData = assessment.HasData,
                olderThanDays,
                cutoffUtc = cutoff,
                activeCount = metrics.ActiveCount,
                supersededCount = metrics.SupersededCount,
                staleCount = metrics.StaleCount,
                staleRatioPercent = assessment.StaleRatioPercent,
                untaggedActiveCount = metrics.UntaggedActiveCount,
                untaggedRatioPercent = assessment.UntaggedRatioPercent,
                duplicateRelationCount = metrics.DuplicateRelationCount,
                reflectionCount = metrics.ReflectionCount,
                warnings = assessment.Warnings,
                stalePreview,
            }, JsonOpts));
        }
        else
        {
            Console.WriteLine($"LLM Memory Hygiene — Status: {assessment.Status} (hasData={assessment.HasData})");
            Console.WriteLine($"  Active notes:        {metrics.ActiveCount}");
            Console.WriteLine($"  Superseded notes:    {metrics.SupersededCount}");
            Console.WriteLine($"  Stale (>{olderThanDays}d):      {metrics.StaleCount} ({(assessment.StaleRatioPercent is { } sr ? $"{sr:0.0}%" : "n/a")})");
            Console.WriteLine($"  Untagged active:     {metrics.UntaggedActiveCount} ({(assessment.UntaggedRatioPercent is { } ur ? $"{ur:0.0}%" : "n/a")})");
            Console.WriteLine($"  Dup/superseded rels: {metrics.DuplicateRelationCount}");
            Console.WriteLine($"  Reflections:         {metrics.ReflectionCount}");
            if (assessment.Warnings.Count > 0)
            {
                Console.WriteLine("  Warnings:");
                foreach (var w in assessment.Warnings)
                    Console.WriteLine($"    - {w}");
            }
            if (stalePreview.Count > 0)
            {
                Console.WriteLine($"  Oldest stale notes (top {stalePreview.Count}):");
                foreach (var s in stalePreview)
                    Console.WriteLine($"    {s.Id:D}  {s.CreatedAt:yyyy-MM-dd}  {s.Snippet}");
            }
        }

        if (failOnStale && metrics.StaleCount > 0)
            return 2;

        return 0;
    }

    private static void PrintHelp() =>
        Console.WriteLine(
            """
            memory hygiene — audit active/superseded/stale notes and duplicate relations

            Options:
              --connection-string <cs>   PostgreSQL connection string (or env MEMORY_CONNSTR)
              --org <uuid>               Optional organization UUID (sets RLS app.organization_id)
              --project <uuid>           Optional project UUID (sets RLS app.project_id & filters project)
              --older-than-days <N>      Staleness threshold in days (default: 90, range: 1..3650)
              --limit <N>                Max stale notes printed in preview (default: 20, range: 1..100)
              --json                     Emit machine-readable JSON for CI/ops pipelines
              --fail-on-stale            Exit with code 2 when any active note exceeds --older-than-days

            Examples:
              memory hygiene --connection-string "..." --json
              memory hygiene --org <org-uuid> --project <proj-uuid> --older-than-days 60 --fail-on-stale
            """);

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 64;
    }

    private static (string? connStr, Dictionary<string, string> opts, HashSet<string> flags) ParseArgs(string[] args)
    {
        var connStr = Environment.GetEnvironmentVariable("MEMORY_CONNSTR");
        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < args.Length; i++)
        {
            var key = args[i];
            if (key is "--json" or "--fail-on-stale")
            {
                flags.Add(key);
                continue;
            }
            if (i + 1 >= args.Length) break;
            var value = args[++i];
            if (string.Equals(key, "--connection-string", StringComparison.OrdinalIgnoreCase))
                connStr = value;
            else
                opts[key] = value;
        }

        return (connStr, opts, flags);
    }

    private sealed record StaleNotePreview(Guid Id, DateTimeOffset CreatedAt, string Snippet);
}
