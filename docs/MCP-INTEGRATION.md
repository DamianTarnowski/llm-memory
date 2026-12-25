# Connect an assistant

[Server setup](GETTING-STARTED.md) · [Evidence contract](EVIDENCE.md) · [Privacy](PRIVACY.md)

LLM Memory exposes the same [tools](../src/Memory.Mcp) through a local process and an HTTP endpoint. Choose one connection for each project. Giving a client access to the server gives it access to that project's data and write tools.

## HTTP

Start `Memory.Api` with a restricted database login. Configure your MCP client for Streamable HTTP at `http://localhost:5221/mcp` during local development, or use your own HTTPS URL. Supply a regular project key in the `Authorization: Bearer …` header through the client's secret store.

The HTTP server resolves the organization, user and project from this key. It does not need tenant IDs in tool arguments. Use separate project keys for different projects. The [HTTP round trip](../scripts/qa/roundtrip.py) shows initialization and invocation against a real process.

## Stdio

The client starts `Memory.Mcp.Stdio` directly. Stdio connects to PostgreSQL itself and has a fixed tenant scope for the lifetime of the process. It does not use a Memory.Api bearer token.

```sh
dotnet build src/Memory.Mcp.Stdio -c Release
```

Set these variables in the process environment or use the ignored `src/Memory.Mcp.Stdio/appsettings.Local.json`. Rebuild if you edit that file, which is copied into the local build output. The [example](../src/Memory.Mcp.Stdio/appsettings.Local.json.example) includes optional model routing. For text recall you need only the storage connection and tenant block.

| Setting | Value |
| --- | --- |
| `MEMORY_Storage__ConnectionString` | Npgsql connection for `memory_app` |
| `MEMORY_Tenant__OrganizationId` | Organization UUID from `memory init` |
| `MEMORY_Tenant__UserId` | User UUID |
| `MEMORY_Tenant__ProjectId` | Project UUID |
| `MEMORY_EmbeddingBackfill__Enabled` | Set to `false` for direct saves in a text-only installation |

For clients accepting a JSON server map, start from [.mcp.json.example](../.mcp.json.example). Use an absolute assembly path if the client's working directory is elsewhere.

```json
{
  "mcpServers": {
    "memory": {
      "command": "dotnet",
      "args": ["/absolute/path/llm-memory/src/Memory.Mcp.Stdio/bin/Release/net11.0/Memory.Mcp.Stdio.dll"]
    }
  }
}
```

The server reserves standard output for protocol messages. Diagnostics go to standard error. Use `tools/list` to inspect method names and required arguments. The [stdio test](../tests/Memory.E2E.Tests/McpStdioTests.cs) starts the built executable with the C# MCP client.

## First calls

A client can pass each object below to `tools/call` as its parameters. A typed save skips extraction. Unless disabled, an in-process worker can call the embedding provider and perform linking after the save.

```json
{
  "name": "save_decision",
  "arguments": {
    "decision": "The night ferry boards at Pier 12.",
    "rationale": "Pier 4 handles freight only."
  }
}
```

```json
{
  "name": "recall_evidence",
  "arguments": { "query": "night ferry", "maxBytes": 512 }
}
```

Read an item's `noteId`, `start` and `text`. Send those three fields unchanged to `verify_memory_quote`. Check the full note before using an excerpt that omits context. When a fact changes, save the replacement first. Then call `supersede_note` with `noteId`, `reason` and the optional `replacementNoteId`.

## Tool index

| Intent | Tools |
| --- | --- |
| Recall and check | `recall_evidence`, `verify_memory_quote`, `search_memory`, `find_related_notes`, `get_entity` |
| Save curated notes | `save_decision`, `save_coding_pattern`, `save_user_preference`, `save_ui_test_finding`, `save_debug_finding` |
| Ingest and summarize | `save_episode`, `reflect` |
| Inspect and correct | `get_memory_stats`, `find_stale_notes`, `list_memory_hygiene`, `supersede_note`, `invalidate_graph_edge` |
| Manage procedures | `save_skill`, `propose_skill`, `get_skill`, `list_skills`, `search_skills`, `promote_skill`, `deprecate_skill`, `skill_feedback`, `synthesize_skills` |

### Search modes

`recall_evidence` defaults to full text. Set `mode` to `hybrid` to use configured retrieval. `search_memory` accepts a separate set of routing controls, including `standaloneQuery`, `memoryTypes`, `variants`, stream flags and weights. Modes include `memory_light`, `memory_medium`, `heavy_rag` and `graph_rag`. `no_rag` and `write_memory` skip retrieval. The latter does not write a note.

Results from `search_memory` include provenance, route details, `abstain` and `abstainReason`. Read the [retrieval architecture](ARCHITECTURE.md) before comparing scores across routes.

### Resources and guidance

- `memory://project` and `memory://core/project-profile` give project context.
- `memory://core/user-preferences`, `memory://core/recent-decisions` and `memory://core/procedures` provide focused views.
- `memory://note/{id}`, `memory://entity/{name}` and `memory://reflection/latest` open records.
- The optional `memory_agent_guidance` prompt describes citation, retention and correction behavior. Review it against your own policy.
