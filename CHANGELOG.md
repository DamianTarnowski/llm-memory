# Changelog

## Unreleased

- **Security:** Cypher sent to Apache AGE is now quoted with an unpredictable tag. Before, text such as an entity name could end the constant and continue as SQL. Update any instance that accepts notes from users you do not fully trust.
- Added the [ranking lab](docs/RANKING.md) alongside the harbor example. Search shows ranks and weights, estimated token usage, memory types and a full-text-only option.
- A note now contributes once per retrieval list at its best rank. Equal totals are ordered by note ID. Graph filters run before the candidate limit. An image query skips the embedding call when there are no eligible images.
- A note too large for the remaining estimate no longer takes a result slot. The first note actually selected determines the reranker confidence check.
- Aligned the implicit web tool packages with the Blazor references for locked restore on SDK 11.0.100 and 11.0.101.

## 2.0.0 · 2026-12-25

[Upgrade from 1.0](docs/GETTING-STARTED.md#upgrading-from-10) · [Try the example](README.md#try-the-demo)

### Evidence and retrieval

- Added `recall_evidence` and `verify_memory_quote` to MCP and the HTTP API. The text route works without a model. Returned quotes have exact offsets, a byte budget and a way to check the current source.
- Added the interactive harbor example and an offline comparison with a prefix baseline. The [results](docs/EVIDENCE.md#comparison) include losses as well as gains.
- Added typed saves, separate note kinds and memory types, weighted routing, filter validation, explicit abstentions, provenance and an evaluation sweep.
- Added active-note import and export, supersession, project statistics, hygiene checks and ZIP manifest verification.

### Integrations and procedures

- Migrated the solution to .NET 11, C# 15, EF Core 11 and the MCP C# SDK 2.4. Public restore uses NuGet.org and project locks.
- Integrated public Ziarno 0.2.0 for named chat tasks and embeddings. Added opt-in provider and database tests.
- Added a separate Kombajn QA profile for installations with the SDK.
- Added versioned procedures, private proposals, per-user automation settings and undo. Transcript ingestion and synthesis are opt-in.

### Operations and compatibility

- New databases create the restricted runtime login without a built-in password. Existing passwords are unchanged. Apply migrations with a separate database owner.
- Protected project routes return 401 without a scope. The API exposes model-free readiness, and configured handlers enforce request limits. The browser reads the published API address and verifies a project key before saving it.
- CLI database dumps now retain note classifications and image vectors. Relational restore supports v1 and v2 inputs in a transaction. ZIP downloads and JSON dumps use a temporary file before replacing the output.
- The API HTTP launch profile and CLI use port 5221. The separate web client uses 5097. Update stdio executable paths to `net11.0`. See [operations](docs/OPERATIONS.md) for what each backup format includes.

## Changes preceding 2.0

### Added
- `Memory.Api.Tests`, `Memory.Llm.Tests` populated with pure-logic tests:
  RRF fusion math, per-variant vector merge, API-key SHA-256 hashing,
  slug generation, `AdminOnlyEndpointFilter` 401/403/200 paths, LLM
  gateway provider routing + named-setting error messages.
- `RrfFuser` extracted from `HybridSearchPipeline` so the four-stream
  fusion math is isolated and unit-testable.
- `InternalsVisibleTo` for `Memory.Pipeline.Tests` and `Memory.Api.Tests`.

### Security
- `TenantHeaderMiddleware` is hard-gated to `IsDevelopment()`. Production
  requires bearer auth; the previous `X-Memory-*` GUID fallback would have
  let any caller impersonate any tenant. **Backwards-incompatible if you
  relied on header-based auth in prod.**
- CORS no longer uses the dev-grade `SetIsOriginAllowed(true) +
  AllowCredentials()` outside Development. Production reads
  `Cors:AllowedOrigins[]` from config; misconfig defaults to no
  cross-origin access.
- `/api/secrets/*` (the OpenBao proxy) now requires admin-scoped API
  keys. New `ApiKey.IsAdmin` column (migration `20260506171421`); mint
  with `memory api-key create --admin`. Tenant keys get 403 here.
- `ApiKeyAuthMiddleware` stashes the resolved `ApiKey` on
  `HttpContext.Items` so downstream policies can inspect role flags
  without re-querying the database.

### Fixed
- `ReflectionBackgroundService` was a no-op: it checked `tenant.Current`
  in a background context where no AsyncLocal scope is set, so every
  cycle skipped silently. It now reads `ReflectionSchedule:Tenants[]`
  explicitly and fans out reflection runs across configured tenants.

### Changed
- Docs no longer hard-code the author's specific Azure infrastructure
  (vault names, App Service hosts, resource group, alt-subscription
  paths). They read as a generic operations guide with `<your-vault>` /
  `<your-host>` placeholders. Smoke-test scripts use generic personas.
- README rewritten with a hero block, a concrete "what it looks like in
  use" interaction shape, and a feature table that surfaces the
  differentiators on first scan.
- `dotnet format` baseline cleared — `--verify-no-changes` is now green.

### Removed
- 5 stale debug artifacts that had been tracked in `scripts/` (raw MCP
  JSON-RPC traces from a long-past dev session). `.gitignore` now
  ignores all dotfiles in `scripts/` to prevent recurrence.
- `.github/workflows/` removed entirely — CI/CD lives on the homelab,
  not on GitHub Actions.

## [1.0.0] - 2026-05-06 — initial public release

First public commit of LLM Memory at
`https://github.com/DamianTarnowski/llm-memory`. Working hybrid retrieval,
multi-note extraction, bi-temporal supersession, A-MEM auto-linking,
reflection hierarchy, multi-tenant RLS, multi-provider LLM, MCP stdio +
HTTP, Blazor admin UI, secret-source chain (Azure KV → OpenBao → JSON),
backup zip, image embeddings via Vertex multimodalembedding@001, webhook
connectors. 60-commit history scrubbed of secrets via `git-filter-repo`
before publish.
