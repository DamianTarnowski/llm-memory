# LLM Memory

**Give an assistant a memory it can cite and correct.** Store decisions across sessions, retrieve the exact lines that matter, and check whether a quote still belongs to an active note. Share one project across MCP clients, the HTTP API, a browser and [WPFLLM for Windows](docs/GETTING-STARTED.md#read-the-same-note-on-windows).

[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4)](global.json)
[![MCP](https://img.shields.io/badge/MCP-stdio%20%2B%20HTTP-12343b)](docs/MCP-INTEGRATION.md)
[![PostgreSQL](https://img.shields.io/badge/PostgreSQL-pgvector%20%2B%20AGE-336791)](docs/GETTING-STARTED.md)
[![Ziarno](https://img.shields.io/badge/Ziarno-0.2.0-086558)](https://github.com/DamianTarnowski/ziarno-net)
[![MIT](https://img.shields.io/badge/license-MIT-82651e)](LICENSE)

[Explain a ranking](#run-the-ranking-lab) · [Download the offline demo](https://github.com/DamianTarnowski/llm-memory/releases/download/v2.0.0/llm-memory-demo.html) · [Connect an assistant](docs/MCP-INTEGRATION.md) · [Run the server](docs/GETTING-STARTED.md) · [Evidence and measurements](docs/EVIDENCE.md) · [Po polsku](README.pl.md)

[![The interactive harbor example shows a correction from Pier 4 to Pier 12, the exact source range and the byte budget.](docs/images/harbor-demo.png)](#try-the-demo)

## Try the demo

The harbor moved passenger boarding from Pier 4 to Pier 12. The old notice still exists. Which one should an assistant quote?

**[Download the interactive HTML example](https://github.com/DamianTarnowski/llm-memory/releases/download/v2.0.0/llm-memory-demo.html)** and open the file in a browser. It works offline and needs no installation. It replays 98 outputs from the C# example across two dates and 49 byte budgets. [How the replay is built and checked](tests/browser/export.spec.mjs).

With the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0), run the example from a fresh checkout. The first restore downloads public NuGet packages. The demo itself needs no database, model, key or container.

This checkout includes the .NET 11 ranking lab. If you already have this revision, start in its root directory and skip the first two commands.

1. `git clone --branch codex/portfolio https://github.com/DamianTarnowski/llm-memory.git`
2. `cd llm-memory`

```sh
dotnet run --project src/Memory.Cli -- demo
```

To explore the [same two notes](examples/Harbor.cs) visually, run the web app and open [localhost:5097/demo](http://localhost:5097/demo). Switch between dates, lower the byte budget and compare the payload to the highlighted original.

```sh
dotnet run --project src/Memory.Web --launch-profile http
```

The CLI and browser use the [same C# excerpt builder](src/Memory.Domain/Evidence.cs) as the server. They start with fixed notes so you can examine exactly what happens after ranking.

## Run the ranking lab

Which note should come first for a ski pickup? **Collection desk** ranks second twice. It beats two notes that each come first in only one list. The [ranking lab](docs/RANKING.md) lets you change the ranks, weights and sources while using the service’s own scoring code.

[![Ranked notes and the contribution from each source. Collection desk wins with two second places.](docs/images/ranking-lab.png)](docs/RANKING.md)

From a checkout containing the lab, start in the repository root with the .NET 11 SDK.

1. `cd src/Memory.Web`
2. `dotnet run -c Release -lp ranking`

[Open the lab](http://127.0.0.1:51185/ranking) · [Check the maths](docs/RANKING.md) · [Run the tests](docs/RANKING.md#reproduce-the-checks)

Choose **Show the tie**. Two votes from position 62 now match one first place. Raise **Full text weight** to 2 and the map wins. On a phone, **Tune ranks** opens the controls. This example runs in the browser without a model or database. It is included in the web project. The standalone harbor file covers the citation example only.

## From a decision to a citation

1. **Write a note.** Use `save_decision` for a curated decision or import existing notes with [the REST API](docs/API.md). Use `save_episode` when a model should extract several notes from raw text.
2. **Recall evidence.** `recall_evidence` returns contiguous text, a note ID, UTF-16 offsets and a flag for partial excerpts. Its default full-text route makes no model calls. Hybrid retrieval is opt-in on this tool.
3. **Check the source.** `verify_memory_quote` checks the supplied range against the current project. Use `memory://note/{id}` to read the whole note. A literal match alone cannot establish that an interpretation is correct.
4. **Correct history.** Save the replacement and use `supersede_note` on the old note. Its quote stops verifying. Historical data remains available for review.

An MCP tool call on a [configured server](docs/GETTING-STARTED.md) looks like this.

```json
{
  "name": "recall_evidence",
  "arguments": { "query": "night ferry", "maxBytes": 320, "maxResults": 3 }
}
```

The equivalent HTTP request is `POST /api/recall` with the `arguments` object as the body. The limit covers the returned JSON, including source metadata. A complete matching line that cannot fit is skipped. If no line fits, the response says `budget_too_small`.

## What runs where

| Component | Role |
| --- | --- |
| [Memory pipeline](docs/ARCHITECTURE.md) | PostgreSQL full-text search, pgvector cosine distance and optional graph retrieval. Weighted reciprocal rank fusion combines the streams. An optional reranker can withhold weak results. |
| [DREAMS research](docs/EVIDENCE.md) | The public implementation reserves space for matching lines before adding context, measures the serialized output and rechecks the source after a correction. |
| [Ziarno](docs/ZIARNO.md) | Route extraction, reranking, reflection and other operations to named tasks. Keep embeddings on an independent route. Uses the public [Ziarno .NET packages](https://github.com/DamianTarnowski/ziarno-net). |
| [Kombajn](docs/KOMBAJN.md) | An optional QA profile exercises a published API and records model usage metadata. The public build and test suite run independently of the private SDK. |
| [Skill library](docs/SKILLS.md) | Store procedures as versioned skills. Keep generated proposals private or publish eligible changes automatically. Review the audit trail and undo the latest publication. |
| [Windows desktop](docs/GETTING-STARTED.md#read-the-same-note-on-windows) | Search active project notes in WPFLLM, inspect the original and recheck a citation before adding it to a chat draft. Text recall needs no model. |
| [Operations](docs/OPERATIONS.md) | Inspect stale notes, export active notes as Markdown or JSON and verify checksums on project archives. |

## Measure what reaches the reader

Finding the right note is only half the problem. A client can discard the relevant sentence when it truncates a long result. Run a small, reproducible comparison at fixed rank.

```sh
dotnet run --project src/Memory.Cli -- demo --compare
```

On [12 synthetic cases](examples/EvidenceComparison.cs) with a 256-byte JSON limit, taking complete lines from the start retained the target in **4/12** cases. Prioritizing a match retained it in **9/12**, with seven gains and two losses. This measures exact text delivered on a deliberately small example. It says nothing about answer accuracy on your corpus. [Inspect the failures and other budgets](docs/EVIDENCE.md#comparison) or [evaluate your own retrieval](docs/EVALS.md).

## Build and contribute

```sh
dotnet restore LlmMemory.sln --locked-mode
dotnet build LlmMemory.sln -c Release --no-restore
dotnet test LlmMemory.sln -c Release --no-build
```

Database and live provider tests require explicit opt-in. The [contributor guide](CONTRIBUTING.md) includes the PostgreSQL, MCP, browser and provider checks. For an existing installation, read the [upgrade notes](docs/GETTING-STARTED.md#upgrading-from-10) before migrating.

[Configuration](docs/CONFIGURATION.md) · [API](docs/API.md) · [Privacy](docs/PRIVACY.md) · [Security](SECURITY.md) · [Changelog](CHANGELOG.md)

[MIT](LICENSE) © Damian Tarnowski
