# HSN Finder AI

Small ASP.NET Core API that returns the HSN codes a product name is plausibly classified under in India, each with its GST rate, most likely first. It sends the product name to an AI model through any OpenAI-compatible endpoint (OpenAI by default; the provider, endpoint, key and model are configuration), validates the model's JSON array and returns the valid pairs in a fixed response envelope.

It is a separately deployable service inside the [intelibill monorepo](../../../README.md) with its own solution; the root `Intelibill.slnx` and the merchant `src/backend/intelibill/Intelibill.slnx` also list its projects, but it shares no code with the other backend projects.

## Stack

- .NET 11 (`net11.0`), ASP.NET Core MVC controllers; SDK pinned by the root `global.json`
- `Microsoft.Extensions.AI` (`IChatClient`) + `Microsoft.Extensions.AI.OpenAI` (over the official `OpenAI` SDK) for the model call
- `Microsoft.Extensions.Resilience` (Polly retry), `IMemoryCache`, ASP.NET Core rate limiter
- `ErrorOr` for service results
- `Microsoft.AspNetCore.OpenApi` + `Scalar.AspNetCore` for the API reference UI

Package versions are pinned in `Sankra.HsnFinder.Api/HsnFinder.Api.csproj`. The local `Directory.Build.props` / `Directory.Packages.props` stop the root build settings and Central Package Management from applying; never add this service's packages to the root `Directory.Packages.props`. The project sets `TreatWarningsAsErrors` itself.

## Layout

```text
src/backend/hsn-finder-ai/
  Sankra.HsnFinder.sln
  Dockerfile                    # container image (build context: repository root)
  Directory.Build.props, Directory.Packages.props   # isolate from root MSBuild/CPM
  Sankra.HsnFinder.Api/
    HsnFinder.Api.csproj        # root namespace HsnFinder.Api
    Program.cs                  # composition root and pipeline
    Controllers/HsnController.cs
    Services/                   # IHsnLookupService, HsnLookupService (model call, cache), HsnSystemPrompt,
                                # HsnReplyParser (strict JSON array parsing and item validation), AiChatOptionsFactory
    Middleware/                 # ApiKeyMiddleware
    Configuration/              # options classes, AiSettings, AddAiChatClient (IChatClient registration)
    Models/                     # Requests, Responses (ApiResponse envelope, HsnSuggestion)
    appsettings.json
    appsettings.secrets.json.example
tests/backend/hsn-finder-ai/
  HsnFinder.Api.Tests/          # xUnit tests (no network)
```

## API

`POST /api/hsn` with header `X-Api-Key` and body `{ "productName": "..." }`.

Success (`200`): `data` is an ordered list of pairs, most likely first. It is empty when the model finds no match (not a product, a service, or no confident heading) and when the model's reply cannot be read.

```json
{
  "success": true,
  "data": [
    { "hsn_number": "10063020", "gst_rate": "5%" },
    { "hsn_number": "10063020", "gst_rate": "0%" }
  ],
  "error": null
}
```

`hsn_number` is 4, 6 or 8 digits. `gst_rate` is a non-negative number followed by `%` (the total GST rate). A code appears more than once when its rate depends on a condition; each code-and-rate pair appears once.

Status codes: `400` (missing product name), `401` (missing or wrong API key, empty body), `429` (rate limit, plain-text body), `503` (the AI provider call failed). A reply that is not a JSON array is not an error: it answers `200` with an empty list and a logged reason. See [architecture_doc/architecture.md](architecture_doc/architecture.md) for details.

## Configuration

Sources, in order (later sources override earlier ones): `appsettings.json`, the ASP.NET Core defaults (environment variables, command line), then optional `appsettings.secrets.json` (gitignored) and .NET user secrets. `Program.cs` adds the last two after the default sources, so a value in `appsettings.secrets.json` or user secrets overrides the same key set as an environment variable.

| Key | Default | Purpose |
|---|---|---|
| `Ai:Endpoint` | `https://api.openai.com/v1` | Base URL of an OpenAI-compatible API |
| `Ai:ApiKey` | empty | Provider key (secret; never commit it) |
| `Ai:Model` | empty | Model or deployment name. The service is run with `gpt-6-luna` (see [Model](#model)) |
| `Ai:Api` | `Responses` | `Responses` or `ChatCompletions` |
| `Ai:ReasoningEffort` | `low` in `appsettings.json` | Optional: `None`, `Low`, `Medium`, `High` or `ExtraHigh` (case-insensitive); any other value stops the host |
| `Ai:Verbosity` | `low` in `appsettings.json` | Optional: `low`, `medium`, `high` (Responses only) |
| `Ai:Store` | `false` | Whether the provider may keep the request and its answer. Sent as `store` on every Responses request (Responses only) |
| `Ai:WebSearch:Enabled` | `true` in `appsettings.json` (`false` if unset) | Adds the hosted web search tool |
| `Ai:WebSearch:Country` | `IN` in `appsettings.json` | Optional ISO country code for the search location (Responses only) |
| `Ai:WebSearch:ContextSize` | `low` in `appsettings.json` | Optional: `low`, `medium`, `high` (Responses only) |
| `ApiKey:Key` | empty | Shared key callers must send in `X-Api-Key` |
| `Cache:TtlDays` | `30` | In-memory cache lifetime per product name (must be greater than 0) |
| `RateLimit:PermitLimit` | `10` | Requests per window (non-positive values fall back to 10) |
| `RateLimit:WindowSeconds` | `60` | Fixed window length (non-positive values fall back to 60) |

The host refuses to start when `Ai:Endpoint` is not an absolute http(s) URL, when `Ai:ApiKey` or `Ai:Model` is empty, or when `Ai:ReasoningEffort` is set to an invalid value. The error names the key and never includes the key's value.

`Ai:ApiKey`, `Ai:Model` and `ApiKey:Key` are empty in the committed `appsettings.json`. For local runs either copy `Sankra.HsnFinder.Api/appsettings.secrets.json.example` to `appsettings.secrets.json` and fill it in, or use user secrets or environment variables:

```bash
dotnet user-secrets set "Ai:ApiKey" "<provider key>" --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api
dotnet user-secrets set "Ai:Model" "<model name>" --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api
# or: export Ai__ApiKey=... Ai__Model=...
```

### Model

The finder is run with OpenAI `gpt-6-luna`. The name is configuration, not code, and is set in three places:

| Where | Value |
|---|---|
| `appsettings.secrets.json.example` (local runs) | `gpt-6-luna` |
| `docker-compose.yml` default for `INTELIBILL_HSN_AI_MODEL` | `gpt-6-luna` |
| Azure Dev: Key Vault secret `hsn-ai-model` | set by an operator; the repository holds only the secret's name |

Changing the model in Azure Dev means setting the secret and restarting the app (see [Deployment](#deployment-azure-dev)); merging a change to this repository does not do it.

The request the service sends needed no change for `gpt-6-luna`: OpenAI's model page lists the Responses API, `reasoning.effort` `low` and the hosted `web_search` tool as supported. It does not mention `text.verbosity`; if the provider rejects it, lookups answer `503` and the fix is to clear `Ai:Verbosity`.

What the request carries, compared with the OpenAI playground's settings:

| Playground setting | Sent by this service |
|---|---|
| Web search: on | `web_search` tool, `user_location.country` and `search_context_size` from `Ai:WebSearch:*` |
| Reasoning effort | `reasoning.effort` from `Ai:ReasoningEffort` |
| Verbosity | `text.verbosity` from `Ai:Verbosity` |
| Store logs: off | `store: false` from `Ai:Store` |
| Reasoning mode: standard | not sent; `standard` is the API default |
| Text format: text | not sent; plain text is the API default |
| Summary | not sent, so no reasoning summary is produced; the service reads only the answer text |

### Switching provider

Change `Ai:Endpoint`, `Ai:ApiKey` and `Ai:Model` to the new provider's values; no code change is needed for any OpenAI-compatible API (for example Azure OpenAI v1, OpenRouter, Groq, Ollama).

- For a provider without the Responses API, set `Ai:Api=ChatCompletions`.
- For a provider without hosted web search, set `Ai:WebSearch:Enabled=false`. It is `true` in `appsettings.json`. Under `ChatCompletions` with it enabled the request carries an empty `web_search_options` object (the country and context size are not sent); `Ai:Verbosity`, the web search country and the context size are sent only when `Ai:Api=Responses`.
- `Ai:Store` is sent as `store` only when `Ai:Api=Responses`. It is `false` by default, so the provider is asked not to keep the product name or the answer; without the field the Responses API stores them. Nothing in this service reads a stored response back. Under `ChatCompletions` the field is not sent.
- For a model or provider without reasoning support, clear `Ai:ReasoningEffort` (set it to empty). Under `ChatCompletions` it is sent as `reasoning_effort`, and `appsettings.json` ships `low`.
- Without web search the answer comes from the model's own knowledge and may be out of date for GST rates.
- A provider with a native, non-OpenAI-compatible API needs one more registration branch in `Configuration/AiServiceCollectionExtensions.cs`; the lookup service only depends on `IChatClient`.

## Build and run

From the repository root:

```bash
dotnet build src/backend/hsn-finder-ai/Sankra.HsnFinder.sln
dotnet run --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api/HsnFinder.Api.csproj
```

Launch profiles listen on `http://localhost:5000` (and `https://localhost:5001` for the `https` profile). The OpenAPI 3.2 document (`/openapi/v1.json`) and the Scalar UI (`/scalar/v1`) are served in every environment and do not require the API key.

## Tests

```bash
dotnet test src/backend/hsn-finder-ai/Sankra.HsnFinder.sln
```

`tests/backend/hsn-finder-ai/HsnFinder.Api.Tests` covers the reply parser (the prompt's example replies, replies that are not a JSON array, item validation), the lookup service (caching, retries, cancellation, the exact system prompt and the messages sent), the chat options built from settings, the OpenAI client wiring against a stubbed HTTP handler, startup validation of the `Ai` settings, and `POST /api/hsn` end to end (`401`, `200` with pairs, `200` with an empty list, `400`, `503`) through `WebApplicationFactory`. No test calls a real provider. The endpoint tests override the whole `Ai` settings object (endpoint, key, model, API, reasoning effort, verbosity, store, web search), `Cache:TtlDays` and `ApiKey:Key` after all configuration sources, so a local `appsettings.secrets.json` or user secrets do not affect them.

## Docker

`Dockerfile` builds the API with the repository root as the build context (it copies `global.json` and this folder only, not the root `Directory.*.props`). The image runs as a non-root user on port 8080, defaults to `ASPNETCORE_ENVIRONMENT=Production` and carries `appsettings.json` but never `appsettings.secrets.json`: the root `.dockerignore` excludes it, because that file is loaded after environment variables and would override them. Provider key, model and shared key therefore come from environment variables.

```bash
docker build -f src/backend/hsn-finder-ai/Dockerfile -t hsn-finder-ai .
```

`docker compose --profile full up -d --build` starts it as `hsn-finder` on `http://127.0.0.1:5279` (override with `INTELIBILL_HSN_FINDER_PORT`), health-checked on `/openapi/v1.json`. The compose file sets a placeholder `Ai__ApiKey` so the stack starts without a provider key; lookups answer `503` until you set `INTELIBILL_HSN_AI_API_KEY` (and, if needed, `INTELIBILL_HSN_AI_MODEL`, `INTELIBILL_HSN_AI_ENDPOINT`, `INTELIBILL_HSN_SERVICE_KEY`) in the git-ignored root `.env` or your shell. The stack's merchant API reaches it at `http://hsn-finder:8080` with the same shared key (`HsnService__BaseUrl`, `HsnService__ApiKey`).

## CI

[`.github/workflows/hsn-finder-ai-ci.yml`](../../../.github/workflows/hsn-finder-ai-ci.yml) restores, builds (`Release`) and runs `dotnet test` on the solution for pull requests to and pushes on `main` that touch `src/backend/hsn-finder-ai/**`, `tests/backend/hsn-finder-ai/**`, the workflow file, or `global.json`. The workflow also builds the container image (`docker build`, no push) and re-runs when `.dockerignore` changes.

## Deployment (Azure Dev)

The service ships with the merchant stack. **Build** (`.github/workflows/build.yml`) validates the `hsn-finder` image on pull requests and publishes it with the merchant API, web and migration images on `main`. **Infra and App Deployment** (`.github/workflows/deploy-dev.yml`) and its `deploy-dev-apps` action update `intelibill-dev-hsn-finder` when **HSN finder** is ticked, before the Merchant API. OpenTofu (`.tofu/envs/dev/hsn-finder.tf`) runs it as an internal Container App with 0.25 vCPU and 0.5 GiB, zero to one replica, its own managed identity and TCP probes on port 8080 (the service has no health endpoint).

An operator enters five secrets in the Dev vault; OpenTofu holds only their names and attaches versionless references.

| Key Vault secret | HSN finder setting | Merchant API setting |
|---|---|---|
| `hsn-ai-endpoint` | `Ai:Endpoint` | — |
| `hsn-ai-api-key` | `Ai:ApiKey` | — |
| `hsn-ai-model` | `Ai:Model` | — |
| `hsn-service-api-key` | `ApiKey:Key` | `HsnService:ApiKey` |
| `hsn-service-base-url` | — | `HsnService:BaseUrl` (the internal origin from `tofu output -json hsn_finder`) |

`hsn-ai-model` must hold `gpt-6-luna`. Everything else uses the `appsettings.json` defaults (Responses API, web search on, `store` off, 30-day cache, 10 requests per 60 seconds). A changed secret reaches a running app only when it restarts (a cold start after scale-to-zero, or `az containerapp revision restart`).

Set all five secrets before the infrastructure apply that attaches them; for first-time placeholder provisioning set `enable_hsn_finder_secrets = false` and remove it once they exist. See [the Dev runbook](../../../.tofu/README.md).

## Docs

- [architecture_doc/architecture.md](architecture_doc/architecture.md) — components, request flow, dependencies, error handling, constraints
