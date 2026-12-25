# Read a search score

[Project overview](../README.md) · [Run the lab](../README.md#run-the-ranking-lab) · [Search API](API.md#ranked-search-and-chat)

## Work through a three-note example

A person asks, “Where do I pick up my skis?” The lab starts with two ranked lists. Their entries are fixed so you can vary one input at a time. No provider generated this example.

- **A · Rental terms.** First in the text vector list, absent from full text. Its contribution is `1/61 ≈ 0.016393`.
- **B · Collection desk.** Second in both lists. Together those contributions give `2/62 ≈ 0.032258`.
- **C · Trail map.** First in the full-text list, absent from the vector list. It ties with A at `1/61 ≈ 0.016393`.

With equal weights of one, the service gives a note `1 / (k + rank)` points for every list that includes it. A rank starts at one. With `k = 60`, a first place contributes `1/61`. Two second places contribute `2/62`. The latter wins, even though neither search put the collection desk first.

[Shared calculation](../src/Memory.Domain/SearchFusion.cs) · [Unit test for the example](../tests/Memory.Pipeline.Tests/SearchFusionTests.cs)

## Make the three notes tie

Select **Show the tie** in the lab. The desk moves to position 62 in both lists. Its two contributions now sum to `2/122`, exactly `1/61`. The three bars have the same length. Note ID determines the display order for equal fusion scores.

On a phone, open **Tune ranks** and move the desk to position 63. Its score falls below the single first places. Reset the example and add a third source. The colour segments show each contribution relative to the leading total. Read the labels below the bars for the numeric values.

### Change a source’s weight

Select **Show the tie** again and raise **Full text weight** to 2. The map now earns `2/61`. The desk earns `1/122 + 2/122`, or `3/122`. The map wins. Change the weight to 0.25 and rental terms take the lead. Reset restores equal weights and the original ranks.

A high weight is a way to express a preference. It can promote a map over a note containing the actual pickup instructions. This example tests ranking only. It does not measure answer quality. The harbor example starts after ranking and checks the exact excerpt.

[Inspect the harbor example](../README.md#try-the-demo)

The lab calls the same calculation as the service. It does not retrieve the three notes from a database, generate embeddings, apply age weighting or ask a model to rerank them.

## Relate the example to a real search

1. Query expansion can produce several text vector lists. Within a list the best rank for a note counts once. Different variants can vote independently. The merged list receives new positions before it joins the other sources.
2. The four possible sources are text vector similarity, PostgreSQL full-text ranking, graph retrieval and image vector similarity. Only sources that found the note contribute. All four sources apply project, tag, kind, memory type and date filters before selecting candidates.
3. `provenance.fusion` contains `k`, four optional ranks, their weights and the sum. Each list contributes `weight / (k + rank)` for the highest occurrence of that note. A missing rank contributes zero. The public fields `fromBm25` and `bm25Score` keep their previous names. The current SQL uses PostgreSQL `ts_rank` with `plainto_tsquery`.
4. Earlier clients use `fromVector` for either kind of embedding. For compatibility, `vectorScore` remains the larger of the two vector contributions. If both text and image match, adding the legacy fields understates the fusion score. Use `fusion.score` or recompute it from the ranks and weights.
5. The final `score` may differ from `fusion.score` after age weighting or reranking. A model's relevance score, when present, appears separately as `rerankerScore`.

[Merge and tie handling](../src/Memory.Pipeline/Search/RrfFuser.cs) · [Retrieval pipeline](../src/Memory.Pipeline/Search/HybridSearchPipeline.cs) · [HTTP representation](../src/Memory.Api/SearchReply.cs)

## Fit whole notes into a budget

A positive `maxTokens` sets an estimated context allowance. A note costs `32 + ceil(content.Length / 3.8)` using the .NET string length. This estimates content plus a fixed allowance. It does not count the entire request, response metadata, or the exact tokens of any model.

With a budget of 33, the note “train” costs 34 and is skipped. The next note, “bus”, costs 33 and fits exactly. When `maxResults` is one, selection stops there. The skipped count refers only to the notes examined and rejected for size.

If the service checks reranker confidence, it tests the first note that actually fits. A high score on an omitted note cannot qualify a weaker replacement. An abstention returns no notes and reports zero tokens used.

For an exact serialized byte limit, use the recall endpoint. The token estimate above applies to complete notes in ranked search.

[Recall and verify](API.md#recall-and-verify) · [Selection code](../src/Memory.Pipeline/Search/SearchWindow.cs) · [Boundary tests](../tests/Memory.Pipeline.Tests/SearchWindowTests.cs)

## Reproduce the checks

From the repository root, with the .NET 11 SDK, run the focused set.

1. `cd tests/Memory.Pipeline.Tests`
2. `dotnet test --filter Category=Rank`

The selection covers 42 cases in four ranking test classes. To exercise the HTTP shape, return to the repository root and run these two commands.

1. `cd tests/Memory.Api.Tests`
2. `dotnet test --filter SearchReply`

These checks serialize the API response and read it with the web client’s record types. The browser checks exercise the tie, weight slider and reset using the keyboard.

[Browser tests](../tests/browser/ranking.spec.mjs) · [Run the browser checks](../CONTRIBUTING.md#browser)

## Try full text on your own notes

With the API and a project configured, open **Search** and enable **Full text only**. This sends an explicit route that uses PostgreSQL. It disables vector search, graph retrieval, image search, query expansion and model reranking. You can inspect a hit under **How the scores combined**.

Try a budget of 32 first. No nonempty note can fit. Increase it and search again. **Clear filters** clears the budget, dates, types and tags while preserving the choice of full text. Turning that mode off returns control to the server’s normal routing policy, which can use paid providers.

[HTTP search](API.md#ranked-search-and-chat) · [Browser check with a live local API](../tests/browser/connected.mjs) · [PostgreSQL and MCP checks](../scripts/qa/roundtrip.py)

## Check filtering on PostgreSQL

The graph query considers only entities that received PageRank weight. The shared filters apply before each source limits its list. Matching any requested tag is sufficient for the tag filter. Kind, memory type and date constraints still apply. Date bounds include both endpoints and use UTC.

The first database test uses a small schema with eleven notes. Some high-scoring notes fall outside the filters. The two eligible graph hits tie despite matching different entities. Full-text search also finds notes with no eligible graph mention. The test checks both returned notes, the winning note with a one-note limit, the result with filters removed and the two one-sided date ranges.

[Graph query](../src/Memory.Pipeline/Search/GraphNoteFilter.cs) · [Shared filters](../src/Memory.Pipeline/Search/SearchFilters.cs) · [PostgreSQL test](../tests/Memory.Pipeline.Tests/GraphPostgresTests.cs)

The test also checks the optional image lookup before a provider could be called. An absent image table, a superseded note, an image from another project and an image that does not match the filters all leave the image channel inactive unless another eligible image exists.

A second test checks that search releases the connection it opens, even when cancelled. It also checks that a connection borrowed from an existing transaction stays open.

Point `MEMORY_RANK_TEST_DB` at a disposable empty PostgreSQL database through the process environment. The first test needs permission to create a schema. It uses a transaction, refuses an existing `memory` schema and rolls back. It needs neither a model nor a PostgreSQL extension. Run the following commands from the repository root.

1. `cd tests/Memory.Pipeline.Tests`
2. `dotnet test --filter Category=RankPostgres`

With the variable unset, the two tests are skipped. Check for two passes when validating the database path. This exercises the graph and full-text queries on PostgreSQL. It does not evaluate entity extraction or run an end-to-end search.
