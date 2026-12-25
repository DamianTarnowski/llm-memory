# Evidence after retrieval

[Interactive example](../README.md#try-the-demo) · [Window builder](../src/Memory.Domain/Evidence.cs) · [Live service](../src/Memory.Pipeline/EvidenceService.cs) · [Tests](../tests/Memory.Domain.Tests/EvidenceWindowTests.cs)

A search engine may find the right note, yet the assistant can miss the decision if the client keeps only the first few lines. The evidence tools carry two lessons from **DREAMS**, the research program behind this work. Measure the text that actually reaches the reader. Check citations against the active source when the answer is used.

This repository contains an independent implementation and a small public comparison. It contains no private DREAMS datasets, model transcripts, binaries or unpublished benchmark scores.

## Offline replay

The [single-file HTML example](https://github.com/DamianTarnowski/llm-memory/releases/download/v2.0.0/llm-memory-demo.html) captures the browser demo at every supported slider value from 256 to 1024 bytes in steps of 16. The [export test](../tests/browser/export.spec.mjs) opens the resulting file offline and checks all 98 combinations of notice date and budget against the original C# output. This replay contains only the fictional example. For a live project, use the API or MCP.

## Recall

```json
{ "query": "night ferry", "maxBytes": 320, "maxResults": 3, "mode": "text" }
```

Send this body to `POST /api/recall` or use the same fields as arguments to `recall_evidence`.

| Field | Default | Contract |
| --- | --- | --- |
| `query` | Required | Nonblank, up to 512 UTF-16 code units |
| `mode` | `text` | `text` uses PostgreSQL full-text search only. `hybrid` uses the configured search pipeline, which may call a provider. |
| `maxResults` | 3 | Examine 1–10 ranked notes |
| `maxBytes` | 2048 | 256–32768 UTF-8 bytes for the JSON body or MCP text, excluding transport framing |

The server ranks notes and reads their current versions again in the caller's project. The window builder removes inactive, duplicate and out-of-scope notes. Then it proceeds in rank order.

1. Prefer a complete line containing the phrase at a word boundary. Otherwise score lines by distinct query terms, considering the first twelve terms. The first fitting line wins ties. Matching ignores case, while the returned text keeps its original case.
2. Reserve space for each selected line and its metadata. When only a semantic match exists, return the whole note if possible. Avoid choosing an arbitrary sentence as its proof.
3. Spend spare bytes on the following line, then the preceding line, then whole notes. Preserve separators, including blank lines and CRLF. Each excerpt is one contiguous range.
4. Check the actual JSON encoding, including escaping, offsets, identifiers and commas. `omitted` counts eligible notes left out of the supplied list. It does not estimate missing results beyond retrieval depth.

The CLI command `dotnet run --project src/Memory.Cli -- demo --json` emits a real example payload. Here is the same payload formatted for reading.

```json
{
  "status": "ok",
  "omitted": 0,
  "items": [
    {
      "noteId": "10000000-0000-4000-8000-000000000012",
      "start": 310,
      "end": 433,
      "noteLength": 571,
      "text": "The night ferry boards at Pier 12. Pier 4 is for freight only.\nThe accessible entrance is on the east side of the terminal.",
      "partial": true
    }
  ]
}
```

`start` is inclusive and `end` is exclusive. Offsets refer to the stored **note**, in UTF-16 code units, as used by C# strings and JavaScript `slice`. The optional `episodeId` identifies the source episode. Extracted notes may paraphrase their episodes, so offsets must never be applied to an episode.

If `partial` is true, inspect the full note before acting on qualifications. For example, an exception can sit several paragraphs away. Two active notes may disagree. Preserve the disagreement or ask the owner to resolve it.

| Status | Meaning |
| --- | --- |
| `ok` | At least one excerpt fits |
| `no_matches` | No eligible notes were returned |
| `abstained` | Retrieval withheld candidates |
| `budget_too_small` | Eligible notes exist, but no complete excerpt fits |

## Verify a quote

Post a quote to `/api/recall/verify` or call `verify_memory_quote`. Copy the text without normalizing whitespace.

```json
{
  "noteId": "10000000-0000-4000-8000-000000000012",
  "start": 310,
  "text": "The night ferry boards at Pier 12. Pier 4 is for freight only."
}
```

The example ID belongs to the offline fixture. On a server, use the actual ID returned from your project. A response of `{"verified":true}` means the exact characters are present at that position in an active project note at check time. An absent, inaccessible or superseded note, an invalid offset or different text returns `false`. No model evaluates truth, authority or whether the quote logically supports an answer.

## Comparison

```sh
dotnet run --project src/Memory.Cli -- demo --compare
```

[Source and all twelve cases](../examples/EvidenceComparison.cs) · [Fictional harbor notices](../examples/Harbor.cs) · [Check the table](../scripts/qa/check-examples.py)

Every case provides one predetermined note, one query and a target line. No retrieval or inference runs here. Both strategies use the same source, complete lines, IDs, JSON fields, encoder and byte limit. The prefix baseline takes as many contiguous lines from the start as fit. The other strategy uses the production window builder. The scoring code alone receives the target text.

| JSON limit | Prefix contains target | Matched window contains target | Gains | Losses | Both miss |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 256 B | 4/12 | 9/12 | 7 | 2 | 1 |
| 512 B | 8/12 | 9/12 | 3 | 2 | 1 |
| 1024 B | 8/12 | 9/12 | 3 | 2 | 1 |

**Why the losses matter.** In one case the literal word “boarding” occurs far from the useful instruction. In another, the exception is at the top and the query terms occur later. The prefix keeps the useful text in both. When a repeated heading wins over a later fact, both strategies can miss the target.

The cases were written to expose behavior, including errors. They are small, related and hand chosen, with no holdout or statistical claim. They measure delivery at a fixed rank. For your own data, [evaluate ranking](EVALS.md) and separately check whether the final answer is supported, complete and current.
