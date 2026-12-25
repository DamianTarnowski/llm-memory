# Configuration reference

[Server setup](GETTING-STARTED.md) · [Ziarno examples](ZIARNO.md) · [Privacy](PRIVACY.md)

Both hosts read .NET configuration. Use double underscores for nested environment keys. The API accepts `Storage__ConnectionString`. The stdio executable additionally reads `MEMORY_`-prefixed settings such as `MEMORY_Storage__ConnectionString`.

## Storage and identity

| Setting | Meaning |
| --- | --- |
| `Storage:ConnectionString` | Runtime Npgsql connection for a restricted database login. If empty, the service tries `ConnectionStrings:memorydb`, `llm_memory`, then `DefaultConnection`. |
| `Storage:Schema`, `Storage:GraphName` | The shipped schema and SQL use `memory` and `memory_graph`. Changing configuration alone does not rename tables or graph labels. |
| `Tenant:OrganizationId`, `Tenant:UserId`, `Tenant:ProjectId` | Required for stdio. The HTTP API obtains the scope from a bearer token. |
| `Tenant:ApiBaseUrl` | Browser API address, default `http://localhost:5221/`. Client-side settings are public. |
| `Cors:AllowedOrigins:0` | Browser origin such as `http://localhost:5097`. Add numbered entries for other trusted origins. |
| `RateLimiting:PermitLimitPerMinute` | Default 180, clamped to 10–10000 per client IP on endpoints assigned the `memory-api` policy |
| `WebhookConnector:SlackSigningSecret` | Slack request signing secret. Required in Production for the Slack webhook. |

## Model providers

The base settings select direct Azure OpenAI chat and OpenAI embeddings but include no usable credentials. Use the [API example](../src/Memory.Api/appsettings.Local.json.example) or [stdio example](../src/Memory.Mcp.Stdio/appsettings.Local.json.example) to select **Ziarno** instead. Those examples use one public provider and an independent 3072-dimensional embedding task. No model is needed for `POST /api/notes/import` and text recall.

| `Llm:ChatProvider` | Required configuration under `Llm` |
| --- | --- |
| `Ziarno` | `Ziarno:ChatTask`, optionally `Ziarno:Tasks` per operation. Define the actual tasks under the root `Ziarno` section. |
| `AzureOpenAI` | `AzureOpenAi:Endpoint`, `AzureOpenAi:ApiKey` and `AzureOpenAi:ChatDeployment`. The gateway appends `/openai/v1` to the endpoint. |
| `OpenAI` | `OpenAi:ApiKey` and a direct model ID in `ChatModel` |
| `Anthropic` | `Anthropic:ApiKey` and `Anthropic:ChatModelId` |
| `AwsBedrock` | `AwsBedrock:Region` and `AwsBedrock:ChatModelId` with AWS credentials supplied to the SDK |
| `GoogleVertex` | `GoogleVertex:ProjectId`, `Location`, `AdcCredentialsPath` and `ChatModelId` under the GoogleVertex section |

`Llm:EmbeddingProvider` accepts `OpenAI`, `AzureOpenAI` and `Ziarno`. The direct OpenAI path uses `Llm:EmbeddingModel`. Azure also needs `AzureOpenAi:EmbeddingDeployment`. Ziarno uses `Llm:Ziarno:EmbeddingTask`. The storage schema expects 3072 text dimensions. `Llm:GoogleVertex:ImageEmbeddingEnabled` controls optional 1408-dimensional image embeddings.

## Retrieval and background work

These settings apply when the requested route permits the stage. A text-only evidence request explicitly bypasses model stages.

| Section | Default | Other settings |
| --- | --- | --- |
| `QueryRouting` | Off | `MaxRecentTurns=6`, `MaxVariants=3`, `MaxPromptChars=6000`, `MaxResultsCap=50` |
| `QueryExpansion` | Off | `MaxQueryWords=4`, `VariantCount=3` |
| `GraphRetrieval` | On | `Iterations=8`, `Alpha=0.15`, `MaxSeeds=8`, `MaxResults=30` |
| `Reranker` | Off | `TopN=20`, `MinRelevance=0.10`, `MaxCharsPerCandidate=600` |
| `TimeDecay` | Off | `HalfLifeDays=30`, `MinMultiplier=0.05` |
| `Abstention` | On | `MinTopScore=0.20` when reranker scores exist |
| `SaveFilter` | Off | `MinScore=0.30` |
| `Linking` | On | `NeighborCount=5`, `MinSimilarity=0.30`, `MinConfidence=0.60` |
| `EmbeddingBackfill` | On | `MaxAttempts=3`, `RetryDelaySeconds=15`. Queue entries are process-local. |
| `ReflectionSchedule` | Off | Initial delay five minutes, interval six hours, `MaxNotesPerRun=30`. Supply `Tenants` entries with `Organization`, `User` and `Project` UUIDs. |
| `MarkdownConnector` | Off | API only. Set `Path` and the three tenant IDs to ingest a folder. |
| `Skills` | Synthesis off | `AutomationMode=Suggest`, `UseEmbeddings=true`, `Security:UntrustedInputForcesReview=true`. [Procedure settings](SKILLS.md) |

Use `Section:Enabled` for the on/off switches. For an installation without providers, also disable embedding backfill and skill embeddings before using typed saves and skill search. A `document_rag` route falls back to the existing retrieval pipeline. This repository does not ship a blob indexing service.

## Secrets and local files

The API starts with the normal host configuration, including development User Secrets under `llm-memory-api`. It then adds `appsettings.Local.json`, OpenBao and Azure Key Vault in that order. A later source can replace a value supplied earlier. Keep each credential in one place. Both local example files are templates. The ignored local settings files are excluded from publish output.

- OpenBao uses `MEMORY_BAO_ADDR` and `MEMORY_BAO_TOKEN` or the pair `MEMORY_BAO_ROLE_ID` and `MEMORY_BAO_SECRET_ID`. Set `MEMORY_BAO_KV_MOUNT` and `MEMORY_BAO_KV_PATHS` for your deployment.
- Azure Key Vault uses `MEMORY_KV_URI` and the configured Azure identity.
- Stdio loads local JSON from its executable directory and reads `MEMORY_` environment overrides last. The local build can contain a copy of the ignored file. Treat build output as private.
- The CLI accepts `MEMORY_CONNSTR` for database commands and `MEMORY_API_URL` plus `MEMORY_API_KEY` for HTTP commands. `MEMORY_DESIGN_CONNSTR` belongs to the design-time EF factory.

Never put secrets into `Memory.Web/wwwroot`, shell scripts, shared MCP configurations, logs or pull requests.
