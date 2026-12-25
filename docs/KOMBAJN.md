# Kombajn QA profile

A normal checkout builds and tests using public NuGet packages. [Public verification](../CONTRIBUTING.md) covers the evidence algorithm, both MCP transports, a PostgreSQL round trip and the browser demo.

Kombajn adds an independent check of a **published** API in an isolated runtime. The runner and SDK are private. This repository publishes the application side of the integration so a contributor can inspect exactly what the profile exercises.

| File | Purpose |
| --- | --- |
| [kombajn.toml](../kombajn.toml) | Publish command, process settings, readiness checks and Playwright suite |
| [Database template](../scripts/qa/baza.toml) | Ephemeral PostgreSQL database with pgvector and EF migrations |
| [HTTP cases](../tests/kombajn-smoke/smoke.spec.mjs) | Service discovery, OpenAPI, health, authentication and the evidence routes |
| [Required cases](../scripts/qa/smoke-required.txt) | Expected test identities. A missing case cannot count as a pass. |
| [Usage adapter](../src/Memory.Api/KombajnAiUsageBridge.cs) | Convert Ziarno usage events to model, outcome, duration and token metadata |
| [Staging script](../scripts/qa/kombajn.sh) | Export committed source, obtain the SDK, record build provenance and run the checks |

## For operators with the SDK

Run from a committed checkout on a machine configured for Kombajn. Supply an approved SDK version and a temporary directory the isolated suite user can traverse. The directory needs space for a build and must support execution.

```sh
KOMBAJN_SDK_VERSION="your-installed-version" bash scripts/qa/kombajn.sh
```

The script exports `HEAD` into a temporary directory without an upstream remote. `kombajn sync` materializes the two NuGet packages and Playwright fixture there. Only that copy receives the `KOMBAJN` compilation symbol, package mappings and regenerated locks. The integration connects the API's data source to the SDK health check, adds the Ziarno activity source, and registers the usage adapter. The staged build is removed on exit. Kombajn retains its normal run report.

The two HTTP cases verify transport behavior. They do not measure retrieval quality, exercise a model or claim to cover graph operations. The [separate database tests](../scripts/qa/with-postgres.sh) use Apache AGE as well as pgvector. Never publish a staged checkout or its package cache.
