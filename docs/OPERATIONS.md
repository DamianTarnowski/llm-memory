# Operations

[Initial setup and upgrades](GETTING-STARTED.md) · [Configuration](CONFIGURATION.md) · [HTTP routes](API.md)

These examples assume a Release build from the repository root. Set `MEMORY_API_URL` and `MEMORY_API_KEY` for HTTP operations. Direct database commands read `MEMORY_CONNSTR`. Keep the migration login separate from the runtime account.

## Check service state

```sh
curl -fsS "$MEMORY_API_URL/api/ready"
curl -fsS "$MEMORY_API_URL/api/stats" -H "Authorization: Bearer $MEMORY_API_KEY"
curl -fsS "$MEMORY_API_URL/api/hygiene/summary" -H "Authorization: Bearer $MEMORY_API_KEY"
```

Readiness checks the migrated database and the runtime role's row-level security on notes. The separate `/api/health` endpoint checks the database and tries to construct the configured chat client. Neither endpoint contacts a model. Test provider access with a deliberate, metered request.

Use `/api/notes/stale?olderThanDays=90` to inspect old notes. Age is a prompt for review. A longstanding decision may still be correct. The CLI hygiene command also supports a JSON report and a nonzero exit on stale material.

```sh
dotnet run --project src/Memory.Cli -c Release --no-build -- hygiene \
  --org <organization-id> --project <project-id> --older-than-days 90 --json
```

## Keep the right kind of backup

| Goal | Format | Recovery boundary |
| --- | --- | --- |
| Move active notes | `GET /api/notes/export?format=json` | Import through `POST /api/notes/import`. New IDs, no vectors, graph or historical versions. Split large exports into batches of at most 200. |
| Inspect a project offline | Project ZIP | Readable JSON and Markdown plus checksums. The verifier checks listed files. This is separate from the CLI restore format. |
| Transfer core relational memory | `memory backup dump` JSON | Restore a single organization to a fresh migrated database. Excludes keys, procedures, automation records and the AGE graph. |
| Recover an entire installation | PostgreSQL backup plus role definitions and protected configuration | Include all required schemas, extensions, secret stores, external files and any deployment-specific data. Test restoration separately. |

### Download and check a project ZIP

```sh
dotnet run --project src/Memory.Cli -c Release --no-build -- backup download --out project.zip
dotnet run --project src/Memory.Cli -c Release --no-build -- backup verify --input project.zip --json
```

Alternatively send the raw ZIP with `Content-Type: application/zip` to `POST /api/backup/verify`. The HTTP verifier caps uploads at 50 MiB, and the web server or reverse proxy may impose a smaller limit. Use the local CLI for larger archives. A matching SHA-256 manifest checks integrity only. Keep an independent trusted copy and protect the archive as private data.

### Move one organization's relational data

Use trusted dumps, a database account with the necessary administrative permissions and a separate, migrated destination. Use the source connection for the first command. Change `MEMORY_CONNSTR` to the destination before the second command.

```sh
dotnet run --project src/Memory.Cli -c Release --no-build -- backup dump \
  --org <organization-id> --output organization.json
```

```sh
dotnet run --project src/Memory.Cli -c Release --no-build -- backup restore \
  --input organization.json
```

The v2 dump reads one consistent snapshot of the selected organization, its users, memberships, projects, episodes, notes, text and image vectors, entity mentions, note relations and reflections. Restore inserts these records in one transaction. Conflicting rows cause a rollback. A v1 dump can only restore the fields it recorded. Missing note kind and memory type default to General and Semantic.

Provision new API keys after restoration. Entity mentions can reference an AGE graph that the JSON dump does not contain. For full recovery, restore PostgreSQL with the graph. The [round-trip check](../scripts/qa/roundtrip.py) verifies the note, kind, history, text index and episode metadata in a fresh database and checks rollback on invalid input.

## Key lifecycle

Create a project-scoped key using [the setup guide](GETTING-STARTED.md#3-create-a-tenant-and-project-key). From an administrative connection, list active keys and revoke by key ID. The list does not contain usable bearer tokens.

```sh
dotnet run --project src/Memory.Cli -c Release --no-build -- api-key list
dotnet run --project src/Memory.Cli -c Release --no-build -- api-key revoke --id <key-id>
```

## Running a persistent service

Use a service manager for PostgreSQL, the API and any reverse proxy. Keep database and application data on persistent storage. Load required secrets before accepting traffic. Check readiness with bounded retries and run a real project lookup after a restart. A successful process start alone cannot confirm database access or that a citation still resolves.

Direct note saves can enqueue embeddings in a process-local channel. In-flight work may be lost on restart. The stored notes remain searchable by full text. Verify vector coverage separately before relying on semantic search. Scheduled reflections require explicit tenants.

The browser app is a separate Blazor WebAssembly project. Serve its published `wwwroot` at the intended origin with a fallback to `index.html` for client routes. Set the API's allowed browser origins and the public `Tenant:ApiBaseUrl`. Do not copy secret files into static hosting.
