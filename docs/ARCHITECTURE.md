# How memory flows

[First run](GETTING-STARTED.md) · [Evidence and measurements](EVIDENCE.md) · [Data handling](PRIVACY.md)

`Memory.Api` serves HTTP and MCP. `Memory.Mcp.Stdio` runs as a separate process with a fixed identity. Both use the same search, ingestion, evidence and procedure services. `Memory.Web` calls the API for real data. Its offline example uses the domain library directly.

```mermaid
flowchart LR
    A[MCP client] -->|stdio| B[Memory.Mcp.Stdio]
    A -->|Streamable HTTP| C[Memory.Api]
    D[Blazor client] -->|REST| C
    E[CLI] -->|HTTP| C
    B --> F[Memory.Pipeline]
    C --> F
    F --> G[Memory.Storage]
    G --> H[(PostgreSQL)]
    F --> I[Memory.Llm]
    I --> J[Ziarno tasks]
    I --> K[Direct providers]
    F --> L[Evidence window]
    M[Offline demo] --> L
    E -->|Database commands| H
```

## What is stored

An [episode](../src/Memory.Domain/Memory.cs) is a source event. A note is a reusable piece of information. A note can point to its source episode, but extracted text can paraphrase the source. Imported notes may have no episode. A note's `Kind` identifies a decision, observation, pattern or other shape. Its `MemoryType` distinguishes semantic, episodic, procedural, preference, document and reflection uses.

PostgreSQL holds relational rows in `memory`, vector columns for text and images, and the AGE graph in `memory_graph`. Note supersession sets `superseded_at`. Historical reads remain possible. Graph edges also carry recorded and invalidated times and optional validity intervals. This lets the graph distinguish a correction date from the interval a relation described. The evidence tools only check current notes.

The API resolves a project key before opening a tenant scope. Stdio gets organization, user and project IDs from configuration. The [connection interceptor](../src/Memory.Storage/Internal/TenantConnectionInterceptor.cs) sets the three PostgreSQL session variables when the connection opens. The runtime role must be subject to row-level security. Graph operations also use project identifiers in the graph layer. Skill automation settings and proposal rows add an individual user condition.

## Ingestion

| Entry point | What happens |
| --- | --- |
| `POST /api/notes/import` | Validate a portable note batch, redact detected secrets, deduplicate active content and write notes. No provider calls. |
| Typed MCP saves | Write one curated note, skipping extraction. Queue the optional embedding and linking work. |
| `save_episode` or `POST /api/episodes` | Unless direct mode is requested, run the configured filter and extractor, embed notes in a batch and record source relationships. |
| `reflect` | Synthesize recent material for a scope. A schedule needs explicit tenants. |

The [backfill channel](../src/Memory.Pipeline/Ingestion/EmbeddingBackfillQueue.cs) is in memory. A successful direct save means the note is durable. It does not guarantee that the embedding exists. Process termination can discard queued work. Use text search until vectors are available. For critical indexing, use synchronous ingestion and verify the resulting embeddings.

## Retrieval

1. **Resolve the query.** An explicit route takes precedence over the optional model router. The default search path uses the original query. The text evidence route supplies an explicit full-text-only route.
2. **Collect candidates.** [Hybrid search](../src/Memory.Pipeline/Search/HybridSearchPipeline.cs) can collect cosine neighbors, PostgreSQL full-text matches, graph PageRank candidates and optional image similarity. Database commands run in sequence. The service completes provider calls outside its own database reads. An image lookup first checks that the current project has an eligible image. Each stream filters candidates before applying its limit. Full text uses `plainto_tsquery('simple', …)` and `ts_rank`. Older wire names contain `Bm25` for compatibility.
3. **Fuse ranks.** [Weighted reciprocal rank fusion](../src/Memory.Pipeline/Search/RrfFuser.cs) adds `weight / (60 + rank)` for each contributing stream. Multiple vector variants are fused before the cross-stream merge. A note contributes at its best rank once per list. Equal totals are ordered by note ID. The [fusion trace](RANKING.md) separates image and text ranks and includes the route weights.
4. **Order and filter.** Time decay and a model reranker are optional. A reranker failure falls back to fused ordering. Selection skips whole notes that exceed the remaining estimated token budget. The confidence check uses the first selected note. No candidates, an exhausted budget or a low reranker score can produce an explicit abstention.
5. **Produce an answer for the caller.** `search_memory` returns ranked notes and provenance. `recall_evidence` re-reads current notes after ranking and packs source ranges under an exact serialized byte budget. `verify_memory_quote` checks the supplied range on a fresh read.

The evidence layer is deliberately separate from ranking. [The comparison](EVIDENCE.md#comparison) holds the candidate constant, so a packing failure cannot masquerade as a retrieval failure.

## Procedures and automation

[SkillAutomation](../src/Memory.Pipeline/Skills/SkillAutomation.cs) records private proposals separately from shared procedures. An application or reversal checks the expected version while the database row is locked. The version snapshot, state transition and audit entries are committed together. Embedding refresh happens after commit. [Skill settings and behavior](SKILLS.md) describe user controls.

## Repository map

| Path | Responsibility |
| --- | --- |
| [Memory.Domain](../src/Memory.Domain) | Identifiers, notes, skills, evidence and portable archive verification |
| [Memory.Tenancy](../src/Memory.Tenancy) · [Memory.Storage](../src/Memory.Storage) | Request scope, EF Core mappings, migrations, graph and vectors |
| [Memory.Llm](../src/Memory.Llm) · [Memory.Pipeline](../src/Memory.Pipeline) | Provider tasks, search, ingestion, linking, reflections and skill synthesis |
| [Memory.Mcp](../src/Memory.Mcp) · [Memory.Mcp.Stdio](../src/Memory.Mcp.Stdio) | Tools, resources, prompts and local transport |
| [Memory.Api](../src/Memory.Api) · [Memory.Web](../src/Memory.Web) · [Memory.Cli](../src/Memory.Cli) | HTTP, browser and command line |
| [Memory.Secrets](../src/Memory.Secrets) · [Memory.ServiceDefaults](../src/Memory.ServiceDefaults) | Optional secret sources and instrumentation |
| [Memory.AppHost](../Memory.AppHost) | Optional orchestration of the API using an external `memorydb` connection |
| [examples](../examples) · [tests](../tests) | Reproducible examples and automated checks |
