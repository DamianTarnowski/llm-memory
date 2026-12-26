# Run LLM Memory

[Overview](../README.md) · [MCP](MCP-INTEGRATION.md) · [Configuration](CONFIGURATION.md) · [Operations](OPERATIONS.md)

The [interactive example](../README.md#try-the-demo) runs on fictional notes in the browser. The steps below create persistent storage for your own notes. Start with PostgreSQL full-text recall. Add a model when you need extraction, embeddings or a generated answer.

## 1. Build

Use the .NET 11 SDK, Git and PostgreSQL 17 with `vector` and `age` installed for that server version. The shell examples use Bash. The [automated round trip](../scripts/qa/roundtrip.py) exercises the same flow on Linux with a temporary database.

The commands target `codex/portfolio`, which contains the .NET 11 project files. Use the root of your checkout if you have already downloaded this revision.

1. `git clone --branch codex/portfolio https://github.com/DamianTarnowski/llm-memory.git`
2. `cd llm-memory`

```sh
dotnet restore LlmMemory.sln --locked-mode
dotnet build LlmMemory.sln -c Release --no-restore
```

Run the remaining commands from the repository root. Start in a clean checkout before creating `appsettings.Local.json`. A value in that file can override an API environment setting.

## 2. Create and migrate the database

Use an administrative PostgreSQL account for setup. The PostgreSQL tools below use your usual connection and authentication settings. Load `age` on the server as required by your installation.

```sh
createdb llm_memory
psql -X -v ON_ERROR_STOP=1 -d llm_memory -f scripts/init-db.sql
```

Set `MEMORY_CONNSTR` to the migration account's Npgsql connection string in this shell. For example, with PostgreSQL authentication already configured through a password file, use `Host=localhost;Database=llm_memory;Username=postgres`.

```sh
Storage__ConnectionString="$MEMORY_CONNSTR" \
  dotnet run --project src/Memory.Api -c Release --no-build --no-launch-profile -- --migrate
```

The bootstrap creates extensions and the AGE graph. The migration command creates tables, policies and grants, then exits. It can be run again.

If the migration account can create roles, it creates `memory_app` without a password. For password authentication, set a password interactively with `\password memory_app` in `psql`. An operator without role creation rights needs the DBA to provision the login first. This role is cluster-wide. Check its scope before using an existing role on a shared server.

## 3. Create a tenant and project key

```sh
dotnet run --project src/Memory.Cli -c Release --no-build -- init \
  --org Harbor --user-email dispatcher@example.org --user-name Dispatcher --project ferry
```

Replace the three placeholders, including angle brackets, with the IDs printed by `init`. Keep them for [stdio](MCP-INTEGRATION.md#stdio) if you plan to use it.

```sh
dotnet run --project src/Memory.Cli -c Release --no-build -- api-key create \
  --org <organization-id> --user <user-id> --project <project-id> --name assistant
unset MEMORY_CONNSTR
```

Save the bearer token in a secret store when it is displayed. The API stores only a hash. Use a regular project key for everyday work. An admin key grants additional access to the configured OpenBao storage.

## 4. Start the server

Use the restricted login for every runtime process. It must have `NOSUPERUSER` and `NOBYPASSRLS`. Use a password file or supply the complete connection string through your secret store.

```sh
export Storage__ConnectionString='Host=localhost;Database=llm_memory;Username=memory_app'
dotnet run --project src/Memory.Api -c Release --no-build --no-launch-profile -- \
  --urls http://localhost:5221
```

In a second terminal, check [readiness](http://localhost:5221/api/ready) and the [OpenAPI document](http://localhost:5221/openapi/v1.json). Readiness requires the migrated database and active row-level security. `/api/health` also attempts to construct the configured chat client and can report `degraded` in a text-only installation.

## 5. Recall your first note

Set `MEMORY_API_KEY` from the saved token in your shell. This example imports the note directly. Neither the import nor text recall calls a model.

```sh
export MEMORY_API_URL=http://localhost:5221
curl -fsS "$MEMORY_API_URL/api/notes/import" \
  -H "Authorization: Bearer $MEMORY_API_KEY" -H 'Content-Type: application/json' \
  -d '{"notes":[{"kind":"Decision","content":"The night ferry boards at Pier 12. Pier 4 is for freight only."}]}'

curl -fsS "$MEMORY_API_URL/api/recall" \
  -H "Authorization: Bearer $MEMORY_API_KEY" -H 'Content-Type: application/json' \
  -d '{"query":"night ferry","maxBytes":320}'
```

Use `noteId`, `start` and `text` from the result to [check the quote](EVIDENCE.md#verify-a-quote). Imported notes are searchable by full text. Import does not generate embeddings or graph links.

For the browser, set `Cors__AllowedOrigins__0=http://localhost:5097` on the API process before starting it. Then run `dotnet run --project src/Memory.Web -c Release --no-build --launch-profile http`, open [Sign in](http://localhost:5097/login), and select **Evidence**. The web client defaults to `http://localhost:5221/`. To point it elsewhere, supply `Tenant:ApiBaseUrl` in the web app's public configuration. Never put credentials under `wwwroot`.

## Read the same note on Windows

The [WPFLLM desktop client](https://github.com/DamianTarnowski/WPFLLM/releases/tag/v2.0.0) is an optional reader for this API. It can inspect the note from step 5 without an embedding model, a chat provider or a local copy of the server database.

1. Extract the Windows x64 ZIP and run `WPFLLM.exe`. Select **Sources**, **LLM Memory**, then **Connection settings**.
2. Enable the connection. Enter the API root (`http://localhost:5221` for the same machine) and a regular project key. For a remote server use HTTPS. Save the settings.
3. Go back to **Sources** and search for `night ferry`. Select the note about Pier 12. The client calls `POST /api/recall`, checks its quote with `POST /api/recall/verify`, then reads the active note at `GET /api/notes/{id}`.
4. Choose **Use in chat**. A fresh verification and note read precede the handoff. The draft includes the note ID and range. Sending the message is a separate action.

The connector only performs reads. Changing the project key invalidates the previous selection. A withdrawn note fails verification. See the [illustrated client guide](https://github.com/DamianTarnowski/WPFLLM/blob/main/docs/MEMORY.md) and [two-project integration test](https://github.com/DamianTarnowski/WPFLLM/blob/main/WPFLLM.Tests/Integration/MemoryServerTests.cs).

## Upgrading from 1.0

1. Take a database backup including roles, schemas, extensions and the graph. Test the restore on a separate database. A note export alone cannot restore the database.
2. Install the .NET 11 runtime and SDK. Stop writers while applying migrations. The API, CLI and stdio process all target `net11.0`.
3. Run `--migrate` with the migration account. Older notes default to semantic memory. The migration path adds the skill library, private automation records and project policies. Existing passwords are unchanged.
4. Start the runtime as `memory_app`. Confirm `/api/ready` returns 200, call `/api/recall` with a known term and verify a current quote. Update older CLI base URLs and stdio assembly paths.
5. The historical `fromBm25` field still denotes the PostgreSQL full-text stream. `search_memory` now includes provenance and abstention details. Invalid HTTP search filters return 400. A token budget can exclude even the first hit.

Roll back by restoring the tested database backup with the previous binaries. Account for new writes made after migration when planning the rollback.
