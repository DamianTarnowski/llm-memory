# Contributing to LLM Memory

[Build the server](docs/GETTING-STARTED.md) · [Architecture](docs/ARCHITECTURE.md) · [Report a security issue](SECURITY.md)

Start with a small example of the behavior you want to change. For retrieval changes, include a case where your preferred strategy loses and say whether you measured ranking, the visible excerpt or the final answer. These are different outcomes.

## Portable checks

The .NET 11 SDK and Git are enough for the default suite. Use a clean checkout and keep local configuration out of commits. The repository pins public NuGet dependencies in project lock files.

```sh
dotnet restore LlmMemory.sln --locked-mode
dotnet build LlmMemory.sln -c Release --no-restore
dotnet test LlmMemory.sln -c Release --no-build
dotnet run --project src/Memory.Cli -c Release --no-build -- demo --compare
```

On Bash the same checks are available through `bash scripts/qa/check.sh`. They include a real stdio MCP handshake, tool discovery and validation without a database. When changing a dependency, run `dotnet restore LlmMemory.sln --force-evaluate` and review the changed lock files.

## Database and transport checks

On Linux, use a regular OS account with Python 3 and PostgreSQL 17 tools, pgvector and Apache AGE installed. Point `PG_BINDIR` at the PostgreSQL 17 bin directory if `pg_config` refers to another version.

```sh
bash scripts/qa/check.sh --postgres
```

[The example checks](scripts/qa/check-examples.py) compare the documented JSON and evaluation table against the built CLI and verify the local documentation links.

The [test wrapper](scripts/qa/with-postgres.sh) initializes a short-lived cluster with no TCP listener in a private temporary directory. It stops the cluster on exit. The suite creates unique databases, applies migrations and runs reads and writes as a role subject to RLS. It exercises graph queries, tracked metadata changes, tenant separation, skill publication and undo.

The [round trip](scripts/qa/roundtrip.py) runs the built CLI and API. It checks repeat migrations, two project keys, import, identical HTTP and MCP output, a source range containing Unicode, a restart, quote invalidation, automation preferences, a ZIP download and both checksum verifiers. No external model is needed. Use a clean test checkout without private settings.

## Browser

Build Release first. With Node.js and npm installed, run the browser checks in their own directory.

```sh
cd tests/browser
npm ci
npx playwright install chromium
npm test
```

Playwright starts the web project on a loopback port. It changes the date and byte limit, verifies the original range and checks for external requests and horizontal overflow. Desktop and phone screenshots are written under `tests/browser/artifacts`. Review a new desktop capture before replacing the one in `docs/images`.

The [ranking checks](tests/browser/ranking.spec.mjs) cover the effect of a weight change, equal scores and the keyboard controls on both screen sizes. The connected test also runs a full-text search against the temporary API with and without room for a complete note.

The [export test](tests/browser/export.spec.mjs) records the exact output from the two fictional notes at all 49 slider positions. It creates `tests/browser/artifacts/llm-memory-demo.html`, reopens it offline and compares every JSON payload and highlighted source range. Only the two built-in demo notes enter this file.

The test renders both LF and CRLF checkouts of the embedded CSS and JavaScript. Only these two assets use the published file's CRLF convention. Source excerpts and JSON keep their original bytes. To compare the entire export with a previously downloaded copy, set `MEMORY_DEMO_REFERENCE` to its absolute path outside the test output directory before running `npm test`. The [2.0.0 release](https://github.com/DamianTarnowski/llm-memory/releases/tag/v2.0.0) includes a checksum for the reference file.

For a connected browser check, publish the web app, then run the same disposable database round trip with the static output. Run these commands from the repository root after installing the browser dependencies.

```sh
dotnet publish src/Memory.Web -c Release --no-restore -o artifacts/site
MEMORY_BROWSER_ROOT="$PWD/artifacts/site/wwwroot" bash scripts/qa/with-postgres.sh python3 scripts/qa/roundtrip.py
```

This test serves the app on loopback, signs in with a temporary project key, verifies an excerpt, reads its source, changes and restores the automation mode, and signs out. The key exists only for this disposable database.

## Live providers

These tests incur charges. Use an account you control, allow only synthetic input and review the actual test before enabling it. Run them separately from the public checks.

- **Ziarno and OpenAI.** Supply `MEMORY_TEST_OPENAI_KEY` and, if applicable, `MEMORY_TEST_OPENAI_ORG` through a secure test environment. Set `RUN_LIVE_TESTS=1` for `dotnet test tests/Memory.Llm.Tests -c Release --no-build --filter FullyQualifiedName~ZiarnoLiveTests`. The [test](tests/Memory.Llm.Tests/ZiarnoLiveTests.cs) issues one short chat request and one embedding request, with no configured fallback or automatic retries.
- **Ziarno pipeline.** With the same direct provider settings, run `RUN_LIVE_TESTS=1 bash scripts/qa/with-postgres.sh dotnet test tests/Memory.Pipeline.Tests -c Release --no-build --filter FullyQualifiedName~ZiarnoPipelineTests`. This separate test extracts a fictional notice, stores its vectors, retrieves the note through hybrid search and verifies its quotation. It uses a chat request and two embedding batches.
- **Azure OpenAI.** Supply `MEMORY_TEST_LLM_ENDPOINT`, `MEMORY_TEST_LLM_KEY` and your `MEMORY_TEST_LLM_CHAT` and `MEMORY_TEST_LLM_EMBED` deployment names. The credential loader also recognizes the stdio local Azure settings. Use `MEMORY_LIVE_LLM_TESTS=1 bash scripts/qa/with-postgres.sh dotnet test tests/Memory.Pipeline.Tests -c Release --no-build --filter FullyQualifiedName~IngestionPipelineTests`. These checks perform extraction and retrieval against a disposable store.

Never include a provider key, raw transcript, model request dump, internal workspace path or private SDK package in a pull request. Report model, limits and aggregate results separately from deterministic tests. The optional [Kombajn profile](docs/KOMBAJN.md) is independent of the public workflow.

## Pull requests

Explain the old behavior, the change and how you tested it. Include a migration and rollback plan for schema changes. Keep public examples reproducible without private services and update the Polish overview if the first-run commands change.
