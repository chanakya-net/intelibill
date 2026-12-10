# intelliBill GST Info Finder

This ASP.NET Core service finds possible HSN codes and GST rates for a product using an OpenAI-compatible model.
It also looks up GST registrations by GSTIN using a configurable data provider.

The existing deployment identifiers, including the `hsn-finder` Compose service and `HsnService` merchant
configuration, retain their current names.

It shares no code with the other backends and builds with its own settings: package versions are pinned in its
csproj, and the local `Directory.Build.props` / `Directory.Packages.props` keep the root build settings out. Never
add its packages to the root `Directory.Packages.props`.

API contract, request flow and error handling: [architecture_doc/architecture.md](architecture_doc/architecture.md).

## Build, run, test

Run from the repository root.

```bash
dotnet build src/backend/hsn-finder-ai/Sankra.HsnFinder.sln
dotnet run --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api/HsnFinder.Api.csproj   # http://localhost:5000
dotnet test --solution src/backend/hsn-finder-ai/Sankra.HsnFinder.sln
```

The API reference is at `/scalar/v1` (no key needed). Tests stub both the AI and GST registration providers.
The [Build workflow](../../../.github/workflows/build.yml) runs the HSN Finder backend suite when its source
or tests change. It builds and scans the service image on pull requests and publishes it with the merchant
stack on `main` after validation passes.

## GST registration lookup

Call `GET /api/v1/gst/{gstin}` with the service's shared `X-Api-Key`.

```bash
curl --include -H "X-Api-Key: ${INTELIBILL_HSN_SERVICE_KEY}" \
  http://127.0.0.1:5279/api/v1/gst/27AAOCM9194L2ZF
```

The `data` object contains stable registration fields for names, status, taxpayer type, dates, address and more.
`data.provider` names the source. `data.sourceDetails` contains its original registration record, including
IndiaCos filing history, compliance and portal checks when available. Integrations that need to run with either
provider should read the stable fields, which can be null when the provider has no value. GSTIN API sample
records carry `data.isTestData: true`.

| Provider setting | Secret setting | Upstream request |
|---|---|---|
| `IndiaCos` (default) | `GstLookup:IndiaCos:ApiKey` | `GET /api/v1/gst/{gstin}` with bearer auth |
| `GstinApi` | `GstLookup:GstinApi:ApiKey` | `GET /v1/gstin/{gstin}?include=profile` with its own `X-Api-Key` |

Select a provider with `GstLookup:Provider` and configure its secret, then restart the service. The public lookup
URL, service key and stable response fields work with both providers. If the selected provider has no key, the
GST lookup returns 503. Successful responses are reusable for 24 hours in an in-memory cache of up to 100 GSTINs
and 32 MiB of response payloads. Cache hits avoid a provider call. A cold lookup or `refresh=true` can use one
provider credit. For a pending result, wait for the interval in `Retry-After` before trying again.

[IndiaCos API documentation](https://indiacos.com/api/docs) · [GSTIN API documentation](https://www.gstinapi.in/docs)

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
| `RateLimit:PermitLimit`, `WindowSeconds` | `10`, `60` | Requests per fixed window, applied separately to HSN and GST registration lookups. |

The host refuses to start without `Ai:ApiKey` or `Ai:Model`, with an endpoint that is not an absolute http(s) URL,
or with an invalid `Ai:ReasoningEffort`.

For local runs, copy `Sankra.HsnFinder.Api/appsettings.secrets.json.example` to `appsettings.secrets.json`
(gitignored) and fill it in, or use user secrets:

```bash
dotnet user-secrets set "Ai:ApiKey" "<provider key>" --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api
dotnet user-secrets set "Ai:Model" "gpt-6-luna" --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api
dotnet user-secrets set "ApiKey:Key" "<shared service key>" --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api
dotnet user-secrets set "GstLookup:IndiaCos:ApiKey" "<IndiaCos key>" --project src/backend/hsn-finder-ai/Sankra.HsnFinder.Api
```

Both are loaded after environment variables and override them.

## Local Docker stack

The image's digest-pinned .NET SDK and runtime are refreshed with the merchant and licensing images;
a patched host SDK alone does not update a deployed container runtime.

`docker compose --profile full up -d --build` runs it as `hsn-finder` on `http://127.0.0.1:5279`, and points the
merchant API at it. The stack starts before provider keys are configured. A lookup needs a valid key for its
provider. Set these in the git-ignored root `.env`:

| Variable | Sets |
|---|---|
| `INTELIBILL_HSN_AI_API_KEY` | `Ai:ApiKey` |
| `INTELIBILL_HSN_AI_MODEL` | `Ai:Model` (default `gpt-6-luna`) |
| `INTELIBILL_HSN_AI_ENDPOINT` | `Ai:Endpoint` |
| `INTELIBILL_HSN_SERVICE_KEY` | `ApiKey:Key`, shared with the merchant API |
| `INTELIBILL_HSN_FINDER_PORT` | Host port (default `5279`) |
| `INTELIBILL_GST_LOOKUP_PROVIDER` | `GstLookup:Provider` (default `IndiaCos`) |
| `INTELIBILL_GST_LOOKUP_INDIACOS_API_KEY` | `GstLookup:IndiaCos:ApiKey` |
| `INTELIBILL_GST_LOOKUP_GSTINAPI_API_KEY` | `GstLookup:GstinApi:ApiKey` |

## Azure Dev

The service is released with the merchant stack, before the merchant API, as the internal Container App
`intelibill-dev-hsn-finder`. OpenTofu points the merchant API's `HsnService:BaseUrl` at its internal origin. An
operator sets the secrets in the Dev Key Vault; the repository holds only their names.

The Key Vault mappings below configure both HSN and GST lookups in Azure Dev. OpenTofu wires both GST provider
secrets via secret-scoped Key Vault references and selects the active provider with `GstLookup__Provider`
(controlled by `TOFU_DEV_GST_LOOKUP_PROVIDER`, default `IndiaCos`).

| Key Vault secret | GST Info Finder setting | Merchant API setting |
|---|---|---|
| `hsn-ai-api-key` | `Ai:ApiKey` | |
| `hsn-service-api-key` | `ApiKey:Key` | `HsnService:ApiKey` |
| `hsn-gst-indiacos-api-key` | `GstLookup:IndiaCos:ApiKey` | |
| `hsn-gst-gstinapi-api-key` | `GstLookup:GstinApi:ApiKey` | |
| `hsn-ai-endpoint` | `Ai:Endpoint`, unless the `TOFU_DEV_HSN_AI_ENDPOINT` GitHub variable is set | |
| `hsn-ai-model` | `Ai:Model` (`gpt-6-luna`), unless the `TOFU_DEV_HSN_AI_MODEL` GitHub variable is set | |

Set them before the infrastructure apply that attaches them; for a first apply without them, set
`enable_hsn_finder_secrets = false`. A changed secret takes effect only when the app restarts. See the
[Dev runbook](../../../.tofu/README.md).
