using System.Text.Json;
using Memory.Domain;
using Npgsql;

namespace Memory.Cli;

internal static class BackupCommand
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "help" or "--help")
        {
            PrintHelp();
            return 0;
        }
        try
        {
            return args[0] switch
            {
                "dump" => await DumpAsync(args[1..]).ConfigureAwait(false),
                "restore" => await RestoreAsync(args[1..]).ConfigureAwait(false),
                "download" => await DownloadAsync(args[1..]).ConfigureAwait(false),
                "verify" => VerifyZip(args[1..]),
                _ => Fail($"Unknown backup sub-command '{args[0]}'."),
            };
        }
        catch (PostgresException ex)
        {
            var reason = ex.SqlState switch
            {
                "42501" => "Insufficient database privileges or tenant scope.",
                "28P01" => "Authentication failed.",
                "23505" => "Conflicting data. Restore into a fresh migrated database.",
                "23503" => "A referenced record is missing.",
                "42P01" => "Missing table. Apply migrations first.",
                _ => "The database rejected the operation.",
            };
            return Fail($"{reason} SQLSTATE {ex.SqlState}. Table {ex.TableName ?? "unknown"}.");
        }
        catch (NpgsqlException) { return Fail("Database connection or command failed. Check connectivity and configuration."); }
        catch (UnauthorizedAccessException) { return Fail("Access denied to the input or destination file."); }
        catch (IOException) { return Fail("File I/O failed. Check the path, free space and permissions."); }
        catch (ArgumentException) { return Fail("Invalid path or connection settings."); }
        catch (HttpRequestException) { return Fail("Backup download failed. Check the server and connection."); }
        catch (TaskCanceledException) { return Fail("Backup operation timed out or was cancelled."); }
        catch (FormatException) { return Fail("Invalid argument format."); }
    }

    private static void PrintHelp() =>
        Console.WriteLine(
            """
            memory backup — export / import / verify tenant data.

            Sub-commands:
              dump      Direct DB dump of a single tenant to a JSON file (admin path —
                        needs the postgres connection string).
              restore   Restore relational rows atomically to a fresh migrated database.
              download  HTTP-based tenant-scoped .zip download via /api/backup/download.
                        Works against the cloud deploy; bearer-token auth. Includes JSON
                        per entity type + Markdown bundle + SHA-256 manifest.
              verify    Compare a downloaded project ZIP with its
                        manifest.json SHA-256 file hashes (fail-closed exit code 2).

            Examples:
              memory backup dump     --connection-string "..." --org <uuid> --output backup.json
              memory backup restore  --connection-string "..." --input backup.json
              memory backup download --api-url https://your-api/ --api-key memk_… --out backup.zip
              memory backup verify   --input backup.zip [--json]
            """);

    private static int VerifyZip(string[] args)
    {
        string? inputPath = null;
        var asJson = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--input" when i + 1 < args.Length: inputPath = args[++i]; break;
                case "--json": asJson = true; break;
                default:
                    if (!args[i].StartsWith("--", StringComparison.Ordinal) && inputPath is null)
                        inputPath = args[i];
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(inputPath))
            return Fail("--input <backup.zip> is required.");

        var report = BackupArchiveVerifier.VerifyFile(inputPath);
        if (asJson)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                status = report.Status.ToString(),
                report.IsValid,
                report.SchemaVersion,
                report.VerifiedFileCount,
                report.TotalNotes,
                report.ActiveNotes,
                report.GeneratedAt,
                report.Errors,
            }, JsonOpts));
        }
        else if (report.IsValid)
        {
            Console.WriteLine($"Backup VALID: {report.VerifiedFileCount} archived file(s) matched SHA-256 (notes={report.TotalNotes}, active={report.ActiveNotes}).");
        }
        else
        {
            Console.Error.WriteLine($"Backup INVALID ({report.Errors.Count} error(s)):");
            foreach (var err in report.Errors)
                Console.Error.WriteLine($"  - {err}");
        }

        return report.IsValid ? 0 : 2;
    }

    private static async Task<int> DownloadAsync(string[] args)
    {
        var apiUrl = Environment.GetEnvironmentVariable("MEMORY_API_URL") ?? "http://localhost:5221";
        var apiKey = Environment.GetEnvironmentVariable("MEMORY_API_KEY");
        var outPath = "./memory-backup.zip";
        var includeEmbeddings = true;
        var includeImageEmbeddings = true;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--api-url" when i + 1 < args.Length: apiUrl = args[++i]; break;
                case "--api-key" when i + 1 < args.Length: apiKey = args[++i]; break;
                case "--out" when i + 1 < args.Length: outPath = args[++i]; break;
                case "--no-embeddings": includeEmbeddings = false; break;
                case "--no-image-embeddings": includeImageEmbeddings = false; break;
            }
        }
        if (apiKey is null) return Fail("--api-key (or MEMORY_API_KEY) required.");

        using var http = new HttpClient { BaseAddress = new Uri(apiUrl), Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

        var url = $"/api/backup/download?includeEmbeddings={includeEmbeddings}&includeImageEmbeddings={includeImageEmbeddings}";
        Console.WriteLine($"Streaming backup from {apiUrl}{url}…");
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return Fail($"API returned HTTP {(int)resp.StatusCode}.");
        }

        await using var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
        await WriteAtomicAsync(outPath, file => stream.CopyToAsync(file)).ConfigureAwait(false);
        var size = new FileInfo(outPath).Length;
        Console.WriteLine($"Wrote {size:N0} bytes → {Path.GetFullPath(outPath)}");
        return 0;
    }

    private static async Task<int> DumpAsync(string[] args)
    {
        if (!TryParseFlags(args, ["--org", "--output"], out var connStr, out var opts))
            return Fail("Specify --org, --output and a valid --connection-string or MEMORY_CONNSTR.");
        if (!opts.TryGetValue("--org", out var orgStr) || !Guid.TryParse(orgStr, out var orgId))
            return Fail("--org <uuid> required.");
        if (!opts.TryGetValue("--output", out var outPath))
            return Fail("--output <file.json> required.");

        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);

        await using var snapshot = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        await using (var setOrg = conn.CreateCommand())
        {
            setOrg.CommandText = $"SET LOCAL app.organization_id = '{orgId:D}';";
            await setOrg.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var bundle = new Dictionary<string, object?>
        {
            ["dump_version"] = 2,
            ["dumped_at"] = DateTimeOffset.UtcNow,
            ["organization_id"] = orgId,
        };

        bundle["organization"] = await ReadRowAsync(conn, "SELECT id, slug, name, created_at FROM memory.organizations WHERE id = @org", ("org", orgId));
        bundle["users"] = await ReadAllAsync(conn, "SELECT u.id, u.email, u.display_name, u.created_at FROM memory.users u JOIN memory.memberships m ON m.user_id = u.id WHERE m.organization_id = @org", ("org", orgId));
        bundle["memberships"] = await ReadAllAsync(conn, "SELECT organization_id, user_id, role, granted_at FROM memory.memberships WHERE organization_id = @org", ("org", orgId));

        var projectIds = (await ReadAllAsync(conn, "SELECT id FROM memory.projects WHERE organization_id = @org", ("org", orgId)))
            .Select(d => Guid.Parse(d["id"]!.ToString()!)).ToList();

        bundle["projects"] = await ReadAllAsync(conn, "SELECT id, organization_id, slug, name, embedding_model, created_at FROM memory.projects WHERE organization_id = @org", ("org", orgId));

        var episodes = new List<Dictionary<string, object?>>();
        var notes = new List<Dictionary<string, object?>>();
        var embeddings = new List<Dictionary<string, object?>>();
        var images = new List<Dictionary<string, object?>>();
        var mentions = new List<Dictionary<string, object?>>();
        var relations = new List<Dictionary<string, object?>>();
        var reflections = new List<Dictionary<string, object?>>();

        foreach (var pid in projectIds)
        {
            await using (var setProj = conn.CreateCommand())
            {
                setProj.CommandText = $"SET LOCAL app.project_id = '{pid:D}';";
                await setProj.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            episodes.AddRange(await ReadAllAsync(conn,
                "SELECT id, project_id, source, content, occurred_at, ingested_at, metadata FROM memory.episodes WHERE project_id = @p",
                ("p", pid)));
            notes.AddRange(await ReadAllAsync(conn,
                "SELECT id, project_id, source_episode_id, content, context_description, keywords, tags, created_at, superseded_at, kind, memory_type FROM memory.notes WHERE project_id = @p",
                ("p", pid)));
            embeddings.AddRange(await ReadAllAsync(conn,
                "SELECT note_id, project_id, embedding_model, dimensions, embedding::text AS embedding, created_at FROM memory.note_embeddings WHERE project_id = @p",
                ("p", pid)));
            images.AddRange(await ReadAllAsync(conn,
                "SELECT id, note_id, project_id, model_id, dimensions, embedding::text AS embedding, created_at FROM memory.image_embeddings WHERE project_id = @p",
                ("p", pid)));
            mentions.AddRange(await ReadAllAsync(conn,
                "SELECT note_id, entity_id, project_id, created_at FROM memory.note_entity_mentions WHERE project_id = @p",
                ("p", pid)));
            relations.AddRange(await ReadAllAsync(conn,
                "SELECT note_id, related_note_id, project_id, relation_type, confidence, similarity, description, created_at FROM memory.note_relations WHERE project_id = @p",
                ("p", pid)));
            reflections.AddRange(await ReadAllAsync(conn,
                "SELECT id, project_id, scope, summary, generated_at, generator_model FROM memory.reflections WHERE project_id = @p",
                ("p", pid)));
        }

        await snapshot.CommitAsync();
        if (bundle["organization"] is null) return Fail("Organization not found.");
        bundle["image_embeddings"] = images;
        foreach (var episode in episodes)
            if (episode["metadata"] is string json)
                episode["metadata"] = JsonSerializer.Deserialize<JsonElement>(json);
        bundle["episodes"] = episodes;
        bundle["notes"] = notes;
        bundle["note_embeddings"] = embeddings;
        bundle["note_entity_mentions"] = mentions;
        bundle["note_relations"] = relations;
        bundle["reflections"] = reflections;

        await WriteAtomicAsync(outPath, file => JsonSerializer.SerializeAsync(file, bundle, JsonOpts)).ConfigureAwait(false);

        Console.WriteLine($"""
            Dumped tenant {orgId:D} to {outPath}:
              users: {((List<Dictionary<string, object?>>)bundle["users"]!).Count}
              projects: {projectIds.Count}
              episodes: {episodes.Count}
              notes: {notes.Count}
              note_embeddings: {embeddings.Count}
              image_embeddings: {images.Count}
              note_entity_mentions: {mentions.Count}
              note_relations: {relations.Count}
              reflections: {reflections.Count}
            """);
        return 0;
    }

    private static async Task<int> RestoreAsync(string[] args)
    {
        if (!TryParseFlags(args, ["--input"], out var connStr, out var opts))
            return Fail("Specify --input and a valid --connection-string or MEMORY_CONNSTR.");
        if (!opts.TryGetValue("--input", out var path) || !File.Exists(path))
            return Fail("--input <file.json> required and must exist.");

        try
        {
            await using var fs = File.OpenRead(path);
            using var document = await JsonDocument.ParseAsync(fs);
            var bundle = document.RootElement;
            if (bundle.ValueKind != JsonValueKind.Object || !bundle.TryGetProperty("dump_version", out var format)
                || format.ValueKind != JsonValueKind.Number || !format.TryGetInt32(out var version) || version is not (1 or 2))
                return Fail("Expected a version 1 or 2 database JSON dump.");

            var org = bundle.GetProperty("organization");
            var orgId = bundle.GetProperty("organization_id").GetGuid();
            var projects = bundle.GetProperty("projects").EnumerateArray().ToArray();
            var projectIds = projects.Select(p => p.GetProperty("id").GetGuid()).ToHashSet();
            if (org.GetProperty("id").GetGuid() != orgId ||
                projects.Any(p => p.GetProperty("organization_id").GetGuid() != orgId) ||
                bundle.GetProperty("memberships").EnumerateArray().Any(m => m.GetProperty("organization_id").GetGuid() != orgId))
                return Fail("The dump has inconsistent organization IDs.");

            var groups = new Dictionary<string, ILookup<Guid, JsonElement>>();
            foreach (var table in ProjectTables)
            {
                if (table.Table == "image_embeddings" && version == 1) continue;
                var rows = bundle.GetProperty(table.Table).EnumerateArray().ToLookup(r => r.GetProperty("project_id").GetGuid());
                if (rows.Any(group => !projectIds.Contains(group.Key)))
                    return Fail($"The dump contains {table.Table} outside the selected projects.");
                groups.Add(table.Table, rows);
            }

            // Do not allow a record in one project to reference a note in another.
            foreach (var project in projectIds)
            {
                var episodes = groups["episodes"][project].Select(e => e.GetProperty("id").GetGuid()).ToHashSet();
                var notes = groups["notes"][project].Select(n => n.GetProperty("id").GetGuid()).ToHashSet();
                foreach (var note in groups["notes"][project])
                {
                    if (note.TryGetProperty("source_episode_id", out var source) &&
                        source.ValueKind != JsonValueKind.Null && !episodes.Contains(source.GetGuid()))
                        return Fail("A note references an episode outside its project.");
                }
                foreach (var name in new[] { "note_embeddings", "note_entity_mentions", "note_relations", "image_embeddings" })
                {
                    if (!groups.TryGetValue(name, out var rows)) continue;
                    foreach (var row in rows[project])
                        if (!notes.Contains(row.GetProperty("note_id").GetGuid()) ||
                            (name == "note_relations" && !notes.Contains(row.GetProperty("related_note_id").GetGuid())))
                            return Fail($"A {name} row references a note outside its project.");
                }
            }

            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await ExecAsync(conn, $"SET LOCAL app.organization_id = '{orgId:D}'");
            var inserted = await InsertRowsAsync(conn, new("organizations", "id, slug, name, created_at"), [org]);
            inserted += await InsertRowsAsync(conn, new("users", "id, email, display_name, created_at"),
                bundle.GetProperty("users").EnumerateArray());
            inserted += await InsertRowsAsync(conn, new("memberships", "organization_id, user_id, role, granted_at"),
                bundle.GetProperty("memberships").EnumerateArray());
            inserted += await InsertRowsAsync(conn, new("projects", "id, organization_id, slug, name, embedding_model, created_at"), projects);

            foreach (var project in projectIds)
            {
                await ExecAsync(conn, $"SET LOCAL app.project_id = '{project:D}'");
                foreach (var table in ProjectTables)
                    if (groups.TryGetValue(table.Table, out var rows))
                        inserted += await InsertRowsAsync(conn, table, rows[project]);
            }
            await tx.CommitAsync();
            Console.WriteLine($"Restored {inserted} relational rows for {orgId:D} in one transaction.");
            Console.WriteLine("API keys, AGE graph data, skills and automation settings require separate provisioning or a database backup.");
            return 0;
        }
        catch (JsonException ex)
        {
            return Fail($"Invalid JSON at line {ex.LineNumber}, byte {ex.BytePositionInLine}.");
        }
        catch (Exception ex) when (ex is KeyNotFoundException or FormatException or InvalidOperationException)
        {
            return Fail("Restore failed. Check the dump format and destination configuration.");
        }
    }

    private sealed record TableSpec(string Table, string Columns, string? Projection = null);

    // All identifiers are literals. Only row values come from the file, via a bound parameter.
    private static readonly TableSpec[] ProjectTables =
    [
        new("episodes", "id, project_id, source, content, occurred_at, ingested_at, metadata",
            "id, project_id, source, content, occurred_at, ingested_at, " +
            "CASE WHEN jsonb_typeof(metadata) = 'string' THEN (metadata #>> '{}')::jsonb ELSE metadata END"),
        new("notes", "id, project_id, source_episode_id, content, context_description, keywords, tags, created_at, superseded_at, kind, memory_type",
            "id, project_id, source_episode_id, content, context_description, keywords, tags, created_at, superseded_at, " +
            "coalesce(kind, 0), coalesce(memory_type, 0)"),
        new("note_embeddings", "note_id, project_id, embedding_model, dimensions, embedding, created_at"),
        new("image_embeddings", "id, note_id, project_id, model_id, dimensions, embedding, created_at"),
        new("note_entity_mentions", "note_id, entity_id, project_id, created_at"),
        new("note_relations", "note_id, related_note_id, project_id, relation_type, confidence, similarity, description, created_at"),
        new("reflections", "id, project_id, scope, summary, generated_at, generator_model"),
    ];

    private static async Task<int> InsertRowsAsync(NpgsqlConnection conn, TableSpec table, IEnumerable<JsonElement> rows)
    {
        var count = 0;
        foreach (var batch in rows.Chunk(128))
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                INSERT INTO memory.{table.Table} ({table.Columns})
                SELECT {table.Projection ?? table.Columns}
                FROM jsonb_populate_recordset(NULL::memory.{table.Table}, @rows::jsonb)
                """;
            cmd.Parameters.AddWithValue("rows", JsonSerializer.Serialize(batch));
            count += await cmd.ExecuteNonQueryAsync();
        }
        return count;
    }

    private static async Task<List<Dictionary<string, object?>>> ReadAllAsync(NpgsqlConnection conn, string sql, params (string name, object value)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in parameters) cmd.Parameters.AddWithValue(n, v);
        var rows = new List<Dictionary<string, object?>>();
        await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            var row = new Dictionary<string, object?>();
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            }
            rows.Add(row);
        }
        return rows;
    }

    private static async Task<Dictionary<string, object?>?> ReadRowAsync(NpgsqlConnection conn, string sql, params (string name, object value)[] parameters)
    {
        var rows = await ReadAllAsync(conn, sql, parameters);
        return rows.FirstOrDefault();
    }

    private static async Task ExecAsync(NpgsqlConnection conn, string sql, params (string name, object value)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in parameters) cmd.Parameters.AddWithValue(n, v);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 64;
    }

    private static bool TryParseFlags(string[] args, string[] allowed, out string connection, out Dictionary<string, string> opts)
    {
        connection = Environment.GetEnvironmentVariable("MEMORY_CONNSTR") ?? "";
        opts = new(StringComparer.OrdinalIgnoreCase);
        if (args.Length % 2 != 0) return false;
        for (var i = 0; i < args.Length; i += 2)
        {
            var key = args[i];
            var value = args[i + 1];
            if (string.IsNullOrWhiteSpace(value) || value.StartsWith("--", StringComparison.Ordinal)) return false;
            if (!key.Equals("--connection-string", StringComparison.OrdinalIgnoreCase) &&
                !allowed.Contains(key, StringComparer.OrdinalIgnoreCase)) return false;
            if (!opts.TryAdd(key, value)) return false;
        }
        if (opts.TryGetValue("--connection-string", out var supplied)) connection = supplied;
        return !string.IsNullOrWhiteSpace(connection);
    }

    private static async Task WriteAtomicAsync(string destination, Func<Stream, Task> write)
    {
        var path = Path.GetFullPath(destination);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".memory-{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            await using (stream)
            {
                await write(stream);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
