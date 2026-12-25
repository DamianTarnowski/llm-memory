# Evaluate retrieval

[Offline packing comparison](EVIDENCE.md#comparison) · [Search pipeline](ARCHITECTURE.md#retrieval) · [CLI implementation](../src/Memory.Cli/EvalCommand.cs)

Use a fixed list of questions with expected note IDs. Measure ranking separately from the visibility of the final quote and the correctness of any answer generated from it.

## Build a reference set

Set `MEMORY_API_URL` and `MEMORY_API_KEY` for a disposable project. Supply your own `eval-queries.json` or generate questions from active notes. Replace the ID below with an ID from that project. Verify that every note is still active and actually supports the question.

```json
{
  "queries": [
    {
      "noteId": "10000000-0000-4000-8000-000000000012",
      "query": "night ferry",
      "memoryTypes": ["Semantic"]
    }
  ]
}
```

An optional `memoryTypes` array constrains retrieval. Include real wording, alternate names, code identifiers, rare questions and corrections in the set. Hold out examples before tuning. If you also test questions that should be refused, track those separately from this single-gold-note format.

Generating queries calls the configured model and sends note content. A query generated from a note is an aid to building a test set, not independent evidence that search works.

```sh
dotnet run --project src/Memory.Cli -- eval gen-queries --count 30 --out eval-queries.json
```

## Run the same queries on several routes

For a model-free comparison on an imported corpus, use `--profiles bm25-only`. The historical profile name selects PostgreSQL full-text ranking with `ts_rank`. Hybrid and vector profiles can call providers.

```sh
dotnet run --project src/Memory.Cli -- eval sweep \
  --in eval-queries.json --top-k 10 --profiles bm25-only --out-dir text-results

dotnet run --project src/Memory.Cli -- eval sweep \
  --in eval-queries.json --top-k 10 \
  --profiles baseline,memory-light,graph-rag,no-reranker,bm25-only,vector-only \
  --out-dir eval-results
```

`eval run` evaluates a single route. Use `--mode`, `--no-graph`, `--no-reranker`, `--no-expansion`, `--no-vector`, `--no-bm25` and `--no-image` to isolate a stage. Verify the effective route in the response.

The sweep writes a per-profile JSON response, `summary.json` and `summary.md`. Reports can include queries, IDs and data from your project. Keep them out of source control.

## Interpret the result

- **Recall@K** measures the fraction of questions where the expected note appears within K hits.
- **MRR** averages reciprocal rank and assigns zero to a missing expected note.
- **Not found** and **abstained** can overlap. A deliberate abstention can avoid an unsupported answer.
- **Mean, p50 and p95 latency** measure the elapsed retrieval time. Record which models and stages ran when comparing profiles.

Use thresholds appropriate to your own corpus. For example, this command checks one profile and exits with code 2 if it misses the configured limits.

```sh
dotnet run --project src/Memory.Cli -- eval gate \
  --summary eval-results/summary.json --profile memory-light \
  --min-recall-at-3 0.95 --min-mrr 0.90 --max-p95-ms 1000 \
  --max-abstained 0 --max-not-found 0
```

Set a threshold to `off` to disable it. Review individual gains and losses. A faster route can lose a critical exception even if aggregate recall barely changes. For an answer-level evaluation, also record the final text, current source version, evidence coverage, unsupported claims and legitimate refusals.
