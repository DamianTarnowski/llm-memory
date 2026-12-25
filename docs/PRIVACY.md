# What leaves the process

The project controls its own database and the text it sends to other services. An assistant connected over MCP may also send tool output to its own model. Check both sides when deciding what to store.

| Operation | Data flow |
| --- | --- |
| `memory demo` and `/demo` | Fixed fictional notes, processed locally. The browser requests the application files. The demonstration does not call an API or a model. |
| Note import, text recall, quote verification | The API reads or writes your PostgreSQL database. The requested text returns to the caller. No model is invoked by these paths. |
| Typed saves and direct notes | The original note enters storage. Deferred embeddings and optional linking may later send text to a provider. |
| Raw episode extraction | The model receives the episode. Notes can be sent for embedding and compared with older notes. |
| Hybrid search | Enabled stages can send a query, recent conversation context, graph seed prompts or candidate excerpts to providers. |
| Chat, reflection and evaluation | Queries, selected notes or prior summaries can enter model prompts. |
| Images | Captioning sends image data to a vision provider. Optional image embeddings use the configured Vertex endpoint. |
| Procedure synthesis | The project can retain compressed, redacted session content. Model stages use selected session text and skill descriptions. |
| Browser | The connected client stores the bearer token in local storage. Sign out to clear it. Opening the graph loads Cytoscape from a third-party CDN. |
| Telemetry | Exporters are operator-configured. The Kombajn usage bridge receives counts, duration, model metadata and outcome. Review other instrumentation separately. |

## A model-free starting point

Use a restricted database login. Import notes via `POST /api/notes/import` and read them with `recall_evidence` in `text` mode. Keep providers unconfigured and set `EmbeddingBackfill:Enabled=false` and `Skills:UseEmbeddings=false` if you also use direct writes or skill search. Leave scheduled reflection, folder ingestion and synthesis disabled. The demo needs no database at all.

## Retention and access

Supersession keeps history. A note may also appear in its original episode, graph edges, embeddings, published versions, generated reflections, skill files and backups. Removing it from current search is insufficient for erasure. Plan deletion and backup retention at the storage layer.

Treat credentials, database dumps, transcripts, vector data and API logs as sensitive. The import and harvesting scanners can miss secrets or redact harmless content. Inspect material before upload. A ZIP manifest detects changes to listed payloads. It does not encrypt the archive or establish who created it.

A project key represents its issuing user in that project. Keep admin keys away from everyday agents. Sharing a project implies sharing its project notes and published skills. Private skill proposals and automation preferences have an additional user scope. The session inbox is project data.

Review provider terms, region, retention and any fallback chain for your deployment. Do not rely on a generic retention period for all models or accounts. See [configuration](CONFIGURATION.md), [Ziarno routing](ZIARNO.md) and [security reporting](../SECURITY.md).
