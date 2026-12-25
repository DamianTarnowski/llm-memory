# HTTP API

[Quick start](GETTING-STARTED.md) · [Evidence](EVIDENCE.md) · [MCP](MCP-INTEGRATION.md) · [Operations](OPERATIONS.md)

The local HTTP launch profile listens on `http://localhost:5221`. Inspect the running service's [OpenAPI document](http://localhost:5221/openapi/v1.json) for request schemas. The API root returns a JSON service directory. The [web client](../src/Memory.Web) runs separately.

Use `Authorization: Bearer <project-key>`. A key binds an organization, user and project. Missing or invalid credentials on project routes return 401. Secret administration requires an admin key. Development also accepts three nonempty UUID headers, `X-Memory-Org-Id`, `X-Memory-User-Id` and `X-Memory-Project-Id`. A valid bearer key takes precedence. Keep Development on trusted local interfaces.

## Probes

| Route | What it checks |
| --- | --- |
| `GET /` | Service version and main endpoints |
| `GET /api/ready` | Database connection, runtime role, migrated tables and row security on notes. Returns 503 when unavailable. |
| `GET /api/health` | Database ping and local chat client construction. No inference or remote credential validation. Can return 503 without a chat configuration. |
| `GET /openapi/v1.json` | HTTP contract |
| `/mcp` | Authenticated MCP transport |

## Recall and verify

Use the default text route for keywords. It performs no inference. Set `mode` to `hybrid` when providers are configured. See [Evidence after retrieval](EVIDENCE.md) for offsets, size limits and refusal reasons.

```sh
curl -fsS "$MEMORY_API_URL/api/recall" \
  -H "Authorization: Bearer $MEMORY_API_KEY" -H 'Content-Type: application/json' \
  -d '{"query":"night ferry","maxResults":3,"maxBytes":320}' > recall.json

jq -e '.items[0] | select(. != null) | {noteId,start,text}' recall.json > quote.json &&
curl -fsS "$MEMORY_API_URL/api/recall/verify" \
  -H "Authorization: Bearer $MEMORY_API_KEY" -H 'Content-Type: application/json' \
  --data-binary @quote.json
```

The second command uses `jq` and only runs verification if there is a quote. Treat both output files as project data. `GET /api/notes/{id}` returns the complete note including its supersession status.

## Notes and episodes

| Route | Behavior |
| --- | --- |
| `GET /api/notes` | Active notes, newest first. `limit` defaults to 50 and caps at 500. Include older versions with `includeSuperseded=true`. |
| `GET /api/notes/{id}` | One note by UUID, or 404 |
| `DELETE /api/notes/{id}` | Mark superseded and return 204. A historical read remains possible. |
| `GET /api/notes/stale` | Audit by `olderThanDays`, default 90. Old age alone does not invalidate a note. |
| `GET /api/notes/export` | Active notes in Markdown or `format=json`, optionally filtered by `kind` and `type`. Default limit 500, maximum 1000. |
| `POST /api/notes/import` | Import a `notes` array of up to 200 notes. Validate, redact detected secrets and skip normalized duplicates. No extraction, embeddings or links. |
| `GET /api/episodes` | Latest source material in the project |
| `POST /api/episodes` | Ingest raw text, optionally with images and metadata |
| `GET /api/reflections` | Recent generated summaries |

Here is a minimal, provider-free import.

```json
{
  "notes": [
    {
      "kind": "Decision",
      "memoryType": "Semantic",
      "content": "The night ferry boards at Pier 12.",
      "tags": ["dispatch"]
    }
  ]
}
```

The API returns `importedCount`, `skippedDuplicateCount`, `secretsRedactedCount` and `importedIds`. A batch that inserts records returns 201. A duplicate-only request returns 200. Imported records receive local IDs.

For extraction, send `{"source":"dispatch","content":"The night ferry boards at Pier 12."}` to `POST /api/episodes`. The provider can split it into atomic notes and extract relations. Set `directNote=true` to bypass model extraction. That path normally defers embedding to an in-process worker. Use the import route for a text-only dataset.

## Ranked search and chat

`POST /api/search` returns `hits`, `totalCandidates`, `abstain`, `abstainReason` and route details. A hit includes `noteId`, `content`, `score`, related entity IDs and retrieval provenance. The historical field `fromBm25` denotes a PostgreSQL `ts_rank` contribution. The score is a ranking signal, not a probability.

```json
{
  "query": "boarding pier",
  "maxResults": 5,
  "kinds": ["Decision", "Observation"],
  "memoryTypes": ["Semantic"],
  "context": { "caller": "dispatcher", "currentTopic": "sailings" },
  "route": {
    "mode": "memory_light",
    "standaloneQuery": "night ferry",
    "useVectorSearch": false,
    "useBm25Search": true
  }
}
```

Each source applies the project, `tags`, `since`, `until`, `kinds` and `memoryTypes` filters before limiting candidates. Dates are inclusive and converted to UTC. Invalid filter names are rejected. A route can specify `variants`, stream flags and weights.

For a matching note, `provenance.fusion` exposes the constant `k`, the four ranks, their weights and the score before age weighting or reranking. A missing rank contributes zero. For example, a single full-text hit at rank 1 with a weight of 1.5 contributes `1.5 / 61`. For compatibility, `fromVector` can mean a text or image match and `vectorScore` is the larger of the two vector contributions.

A positive `maxTokens` packs complete notes in ranking order. The estimate for one note is 32 plus the .NET string length divided by 3.8, rounded up. If the next note would exceed the remaining allowance, selection continues down the list. The effective count limit applies to returned notes. The optional `budget` object gives the limit, estimated use and the number of notes examined but skipped for size. For an exact serialized byte limit, use `/api/recall`.

[Worked example](RANKING.md) · [Routing modes](ARCHITECTURE.md) · [HTTP and browser checks](../scripts/qa/roundtrip.py)

`POST /api/chat` takes `query`, `maxHits`, `maxContextTokens` and optional `context` and `route`. It sends selected notes to the chat provider. The SSE stream starts with a context frame and a numbered list of source IDs, emits text deltas or an error and finishes with `[DONE]`. Generated citations still need checking.

## Inspection and maintenance

| Route | Purpose |
| --- | --- |
| `GET /api/stats` | Project counts and graph availability |
| `GET /api/hygiene`, `GET /api/hygiene/summary` | Supersession, stale notes, missing tags and relations to review |
| `GET /api/entities?name=…`, `GET /api/edges` | Graph inspection |
| `GET /api/backup/download` | Project ZIP. Optional `includeEmbeddings` and `includeImageEmbeddings` flags default to true. |
| `POST /api/backup/verify` | Submit raw ZIP bytes. Returns 200 on success, 422 for a failed checksum report. The API caps the upload at 50 MiB. |
| `POST /api/eval/queries`, `POST /api/eval/run` | [Generate and score retrieval queries](EVALS.md) |
| `POST /api/webhooks/{name}` | Ingest a text or JSON payload in an authenticated project |
| `POST /api/webhooks/slack` | Slack event intake. Configure signing and a project scope. Production refuses an unset signing secret. |
| `GET /api/secrets/status`, `GET /api/secrets/paths` | Admin-only OpenBao status and listing |
| `GET`, `PUT` or `DELETE /api/secrets/data` | Admin-only secret operations. Keep this interface private. |

## Procedures

| Route | Purpose |
| --- | --- |
| `GET /api/skills`, `GET /api/skills/{name}` | List skills or render a named skill as Markdown |
| `POST /api/skills/harvest` | Accept authorized session content when enabled |
| `POST /api/skills/synthesize` | Process the pending inbox when enabled. Can incur model costs. |
| `GET /api/skill-automation/` | Read your mode and latest 100 changes |
| `PUT /api/skill-automation/mode` | Save `{"mode":"Suggest"}` or `{"mode":"AutoExecute"}` |
| `POST /api/skill-automation/{id}/apply` | Publish an unchanged proposal |
| `POST /api/skill-automation/{id}/undo` | Dismiss a suggestion or reverse its most recent publication |

A version conflict returns 409. See [Versioned procedures](SKILLS.md). Routes covered by the `memory-api` limiter return 429 when the configured allowance is exhausted.
