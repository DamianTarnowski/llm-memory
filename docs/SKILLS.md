# Versioned procedures

[Overview](../README.md) · [MCP tools](MCP-INTEGRATION.md) · [Data handling](PRIVACY.md)

A note records a decision or observation. A skill describes a repeatable procedure, when to use it and how to check the outcome. The project stores the skill, its published versions, usage feedback and links to supporting material. The CLI can render published versions to `SKILL.md`.

## Save a procedure

```json
{
  "name": "save_skill",
  "arguments": {
    "name": "check-boarding-notice",
    "description": "Check the latest sailing notice before issuing tickets.",
    "body": "Read the active notice. Check the boarding pier and any exceptions. Quote the notice ID on the dispatch sheet.",
    "publish": false
  }
}
```

An explicit save starts as a draft unless `publish` is true. Use `get_skill` to inspect it and `promote_skill` to publish. A draft cannot replace a published skill. An explicit new publication creates an immutable numbered snapshot. `deprecate_skill` retires a procedure. `skill_feedback` records outcomes for later review.

## Choose a synthesis mode

Open **Skill changes** in the [web client](http://localhost:5097/skills). The selection is stored per project and user. Project keys minted for the same user share this choice. The server default is `Suggest`.

| Mode | On a proposed create or update |
| --- | --- |
| `Suggest` | The proposal is visible to the initiating user. The shared skill stays unchanged until **Apply**. **Dismiss** closes the proposal. |
| `AutoExecute` | Eligible changes are applied immediately. The audit trail and **Undo** remain available. |

By default, untrusted input holds a proposal for review even in automatic mode. The deployment setting `Skills:Security:UntrustedInputForcesReview` controls that policy. The mode applies to synthesized procedures. An explicit `save_skill` call follows its `publish` argument.

**Undo** retires a first publication or republishes the previous snapshot as a new version. Applying a suggestion or undoing a publication checks the expected version inside a database transaction. A later edit takes precedence, and a conflicting request returns HTTP 409. The latest 100 changes are listed. Project audit episodes record the actor and action. The proposal body stays in the user-scoped change record until publication.

## Optional transcript ingestion

Transcript ingestion over HTTP and model synthesis start disabled. Set `Skills:Enabled=true` to enable them. Only submit material you are authorized to retain and send to the configured model. There is no automatic hook installation.

1. Send `POST /api/skills/harvest` with `source` set to `claude-code` and the authorized transcript in `transcript`. Input is content, never a path for the API to open. The project deduplicates content and stores a compressed copy after pattern-based redaction.
2. Run `synthesize_skills` or `POST /api/skills/synthesize?maxSessions=1`. Synthesis can make several model calls. The current parser processes Claude Code sessions. The default run limit is five sessions.
3. Review the result in **Skill changes**. Search and inspect the shared library with `search_skills`, `list_skills` and `get_skill`.

Redaction is best effort. A transcript can still contain private text after redaction. Restrict access to the project and backups. For a text-only skill library, set `Skills:UseEmbeddings=false`. This disables skill vector search and indexing. Synthesis itself still requires a chat model.

## Sync published files

Set `MEMORY_CONNSTR` to the restricted runtime connection. Inspect the plan before selecting the directories you want to update.

```sh
dotnet run --project src/Memory.Cli -- skills sync \
  --org <organization-id> --project <project-id> --dry-run
```

By default sync targets `~/.claude/skills` and `~/.agents/skills`. Override them with `--claude-dir` and `--agents-dir`. Remove `--dry-run` to write the files. The [sync planner](../src/Memory.Domain/SkillSyncPlanner.cs) compares an ownership manifest with local content to identify conflicts. Keep local edits or resolve them explicitly. A database rollback takes effect in local skill directories on the next sync.
