# HSN Finder AI

A small ASP.NET Core API that returns the HSN codes a product name is plausibly classified under in India, each
with its GST rate. It asks an AI model through any OpenAI-compatible endpoint. The merchant API is its only caller.

It shares no code with the other backends and builds with its own settings: package versions are pinned in its
csproj, and the local `Directory.Build.props` / `Directory.Packages.props` keep the root build settings out. Never
add its packages to the root `Directory.Packages.props`.

API contract, request flow and error handling: [architecture_doc/architecture.md](architecture_doc/architecture.md).

## Build, run, test

Run from the repository root.

```bash
dotnet build src/backend/hsn-finder-ai/Sankra.HsnFinder.sln
dotnet run --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api/HsnFinder.Api.csproj   # http://localhost:5000
dotnet test src/backend/hsn-finder-ai/Sankra.HsnFinder.sln
```

The API reference is at `/scalar/v1` (no key needed). No test calls a real AI provider.
`.github/workflows/hsn-finder-ai-ci.yml` builds, tests and builds the image for every change to this service.

## Configuration

| Key | Default | Purpose |
|---|---|---|
| `Ai:Endpoint` | `https://api.openai.com/v1` | Base URL of an OpenAI-compatible API. |
| `Ai:ApiKey` | empty | Provider key. Secret. |
| `Ai:Model` | empty | Model or deployment name. The service runs with `gpt-6-luna`. |
| `Ai:Api` | `Responses` | `Responses`, or `ChatCompletions` for providers without the Responses API. |
| `Ai:ReasoningEffort` | `low` | Clear it for a model without reasoning. |
| `Ai:Verbosity` | `low` | Responses only. |
| `Ai:Store` | `false` | Whether the provider may keep requests. Responses only. |
| `Ai:WebSearch:Enabled`, `Country`, `ContextSize` | `true`, `IN`, `low` | Hosted web search. Turn it off for providers without it; answers then come from the model alone and can be out of date. |
| `ApiKey:Key` | empty | Shared key callers send in `X-Api-Key`. The merchant API's `HsnService:ApiKey` must match. |
| `Cache:TtlDays` | `30` | In-memory cache lifetime. Must be above 0. |
| `RateLimit:PermitLimit`, `WindowSeconds` | `10`, `60` | Requests per fixed window. |

The host refuses to start without `Ai:ApiKey` or `Ai:Model`, with an endpoint that is not an absolute http(s) URL,
or with an invalid `Ai:ReasoningEffort`.

For local runs, copy `Sankra.HsnFinder.Api/appsettings.secrets.json.example` to `appsettings.secrets.json`
(gitignored) and fill it in, or use user secrets:

```bash
dotnet user-secrets set "Ai:ApiKey" "<provider key>" --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api
dotnet user-secrets set "Ai:Model" "gpt-6-luna" --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api
```

Both are loaded after environment variables and override them.

## Local Docker stack

`docker compose --profile full up -d --build` runs it as `hsn-finder` on `http://127.0.0.1:5279`, and points the
merchant API at it. Without a provider key the stack still starts, but lookups answer 503. Set these in the
git-ignored root `.env`:

| Variable | Sets |
|---|---|
| `INTELIBILL_HSN_AI_API_KEY` | `Ai:ApiKey` |
| `INTELIBILL_HSN_AI_MODEL` | `Ai:Model` (default `gpt-6-luna`) |
| `INTELIBILL_HSN_AI_ENDPOINT` | `Ai:Endpoint` |
| `INTELIBILL_HSN_SERVICE_KEY` | `ApiKey:Key`, shared with the merchant API |
| `INTELIBILL_HSN_FINDER_PORT` | Host port (default `5279`) |

## Azure Dev

The service is released with the merchant stack, before the merchant API, as the internal Container App
`intelibill-dev-hsn-finder`. OpenTofu points the merchant API's `HsnService:BaseUrl` at its internal origin. An
operator sets the secrets in the Dev Key Vault; the repository holds only their names.

| Key Vault secret | HSN finder setting | Merchant API setting |
|---|---|---|
| `hsn-ai-api-key` | `Ai:ApiKey` | |
| `hsn-service-api-key` | `ApiKey:Key` | `HsnService:ApiKey` |
| `hsn-ai-endpoint` | `Ai:Endpoint`, unless the `TOFU_DEV_HSN_AI_ENDPOINT` GitHub variable is set | |
| `hsn-ai-model` | `Ai:Model` (`gpt-6-luna`), unless the `TOFU_DEV_HSN_AI_MODEL` GitHub variable is set | |

Set them before the infrastructure apply that attaches them; for a first apply without them, set
`enable_hsn_finder_secrets = false`. A changed secret takes effect only when the app restarts. See the
[Dev runbook](../../../.tofu/README.md).
