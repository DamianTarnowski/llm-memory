# Route models with Ziarno

[Ziarno](https://github.com/DamianTarnowski/ziarno-net) is the task router behind the example configuration. The public build restores version **0.2.0** of the core and OpenAI, Google, Anthropic and Ollama adapters from NuGet.org. The application still supports direct clients. The [full-text example](GETTING-STARTED.md#5-recall-your-first-note) needs no credentials for a model.

## Start with a task

The API and stdio server have separate [API](../src/Memory.Api/appsettings.Local.json.example) and [stdio](../src/Memory.Mcp.Stdio/appsettings.Local.json.example) examples. Copy the appropriate file to `appsettings.Local.json` beside its source project, set the runtime connection and, for stdio, the three tenant IDs. Rebuild stdio after changing its local file.

The examples select OpenAI directly through Ziarno. Supply `Ziarno__Providers__openai__ApiKey` from your environment, or use `Ziarno:Providers:openai:ApiKey` in the API project's development User Secrets. The credential belongs to the provider, so the built-in `Llm:OpenAi:ApiKey` setting is unused on this route.

```json
{
  "Llm": {
    "ChatProvider": "Ziarno",
    "EmbeddingProvider": "Ziarno",
    "Ziarno": {
      "ChatTask": "memory-chat",
      "EmbeddingTask": "memory-embed",
      "Tasks": { "Extract": "memory-extract", "Rerank": "memory-rerank" }
    }
  }
}
```

This fragment selects routes. The full examples also define `Ziarno:Providers`, `Ziarno:Models`, `Ziarno:Tasks` and `Ziarno:Embeddings`. A single model alias can handle all three chat tasks. To try a different reranker, define another alias and change `Ziarno:Tasks:memory-rerank:Model`. Leave the embedding route unchanged.

| Operation key | Work |
| --- | --- |
| `Extract` | Turn raw episodes into notes, entities and relations |
| `Filter` | Judge whether a raw episode is worth storing |
| `Route`, `Expand` | Rewrite a query or generate retrieval variants |
| `Rerank`, `Graph` | Score retrieved notes or identify graph seeds |
| `Link`, `Reflect` | Propose note connections or synthesize reflections |
| `Skills` | Synthesize procedures from authorized session data |
| `DescribeImage` | Produce a caption |
| `Evaluate` | Generate queries for the evaluation CLI |

Unmapped operations and conversational chat use `ChatTask`. A mapping names a registered task. No request parameter can supply an arbitrary task name to this map. Choosing an operation mapping does not enable an optional pipeline stage. For example, reranking also requires `Reranker:Enabled`.

## Keep the vector space consistent

The schema stores 3072-dimensional text vectors. Use one embedding model and dimension for indexing and retrieval within a corpus. Changing a model can make old vectors incomparable even if the dimension stays the same. Plan a full re-embedding before switching a populated installation. The public example uses `text-embedding-3-large` at 3072 dimensions. Image vectors follow a separate path.

## Routing, cost and data

- Review [Ziarno configuration](https://github.com/DamianTarnowski/ziarno-net/blob/v0.2.0/docs/configuration.md) before adding any fallback. Every provider that can receive text must be suitable for the project's data.
- `UseKnownPricing` lets the library estimate costs where a price is available. It does not impose a spending cap. Missing prices and estimated usage need separate treatment.
- The [optional Kombajn adapter](../src/Memory.Api/KombajnAiUsageBridge.cs) forwards usage metadata to the QA ledger. Its mapping excludes note content, prompts and completions.
- The [end-to-end provider test](../tests/Memory.Pipeline.Tests/ZiarnoPipelineTests.cs) extracts a note, indexes it in pgvector, runs hybrid recall and checks the resulting quotation against the active note.
- [A gated live test](../tests/Memory.Llm.Tests/ZiarnoLiveTests.cs) sends one synthetic sentence to a named extraction task and to the embedding generator. It checks the answer, vector length, task names, source of usage counts and nonzero cost. See [Contributing](../CONTRIBUTING.md#live-providers) before running it.

## Direct providers

Existing configurations can keep `AzureOpenAI`, `OpenAI`, `Anthropic`, `AwsBedrock` or `GoogleVertex` for chat. The direct text embedding paths are OpenAI and Azure OpenAI. A direct chat provider can be combined with a Ziarno embedding route or vice versa. See [the gateway](../src/Memory.Llm/LlmGateway.cs) for the dispatch and [configuration reference](CONFIGURATION.md) for keys.
