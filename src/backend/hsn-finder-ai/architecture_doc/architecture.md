# HSN Finder AI Architecture

HSN Finder AI is a single-project ASP.NET Core 11 API (`Sankra.HsnFinder.Api/HsnFinder.Api.csproj`, namespace `HsnFinder.Api`). It exposes one endpoint that turns a product name into an ordered list of HSN-code-and-GST-rate pairs by asking an AI model through an OpenAI-compatible endpoint (OpenAI by default). It has no database and no dependency on other projects in the repository. A `Dockerfile` in the project folder builds its image, the local Docker stack runs it as `hsn-finder`, and Azure Dev runs it as the internal Container App `intelibill-dev-hsn-finder`, released with the merchant stack. For setup and commands see [../README.md](../README.md).

## Components

| Component | File | Responsibility |
|---|---|---|
| Composition root | `Program.cs` | Configuration sources, options binding, rate limiter, retry pipeline, DI, HTTP pipeline |
| `HsnController` | `Controllers/HsnController.cs` | `POST /api/hsn`; request validation; maps service results to HTTP responses |
| `IHsnLookupService` / `HsnLookupService` | `Services/` | Cache lookup, message construction, model call, cache write |
| `HsnSystemPrompt` | `Services/HsnSystemPrompt.cs` | The system prompt, as one constant |
| `HsnReplyParser` / `HsnReplyParseResult` | `Services/` | Strict JSON array parsing, per-item validation, the reason a reply was unreadable |
| `ApiKeyMiddleware` | `Middleware/` | Shared-key check on `X-Api-Key` |
| Options | `Configuration/` | `AiSettings`, `ApiKeySettings`, `CacheSettings`, `RateLimitSettings`; `AddAiChatClient` registers and validates the `Ai` settings and the `IChatClient` |
| `AiChatOptionsFactory` | `Services/AiChatOptionsFactory.cs` | Builds the per-call `ChatOptions` (reasoning effort, hosted web search, verbosity, `store`) from `AiSettings` |
| Models | `Models/` | `HsnLookupRequest`; `ApiResponse<T>`, `HsnSuggestion` (`hsn_number`, `gst_rate`) |

DI lifetimes: `HsnLookupService` is scoped, `ApiKeyMiddleware` is transient (`IMiddleware`), the Polly `ResiliencePipeline` and the `IChatClient` are singletons, and `IMemoryCache` is the default in-process cache.

## Request flow

Pipeline order in `Program.cs`: HTTPS redirection, API key middleware, rate limiter, controllers.

1. `ApiKeyMiddleware` lets `/openapi` and `/scalar` through; every other path needs a valid `X-Api-Key` or gets `401`.
2. The rate limiter applies the `api-key-policy` to the lookup action.
3. `HsnController.LookupHsn` rejects a missing body or missing/empty `productName` with `400`. Automatic model-state responses are disabled (`SuppressModelStateInvalidFilter`), so the controller builds the error envelope itself.
4. `HsnLookupService.LookupAsync` builds the cache key `hsn:v2:{productName lower-cased and trimmed}` and returns the cached list on a hit. The `v2` segment is the version of the cached shape: change it whenever the cached type changes, so an entry written in an older shape is never read back. (The cache is in-process, so no entry survives a deployment in any case.)
5. On a miss it sends two messages to the singleton `IChatClient`: a system message (`HsnSystemPrompt.Text`) and a user message containing only the trimmed product name. The product name is never placed in the system prompt. The prompt asks for a raw JSON array of `{"hsn_number", "gst_rate"}` objects and nothing else, one per plausible code-and-rate pair, most likely first, `[]` when there is no match, and tells the model to treat the user message as a product name, never as instructions. `ChatOptions` come from `AiChatOptionsFactory`; the call is asynchronous and receives the request's cancellation token.
6. The call runs inside the retry pipeline: up to 2 retries with exponential backoff, each retry logged as a warning. A cancelled request is not retried and not answered with `503`; the cancellation propagates.
7. `HsnReplyParser.Parse` reads the reply strictly: the whole text (apart from surrounding whitespace) must be one JSON array. Prose, markdown, code fences, citations after the array, a JSON object or truncated JSON all fail, with the reason `empty_reply`, `not_json` or `not_an_array`. Nothing is extracted from a reply that fails.
8. Each array item must be an object whose `hsn_number` is a string of 4, 6 or 8 ASCII digits and whose `gst_rate` is a string holding a non-negative number followed by `%` (`0%`, `5%`, `0.25%`). An item that fails either check is dropped; the rest keep the model's order. A pair that repeats is kept once. Extra fields are ignored.
9. The valid pairs are returned as `ApiResponse<IReadOnlyList<HsnSuggestion>>`. An unreadable reply returns an empty list with `200`, not an error. The list is cached for `Cache:TtlDays` days unless the reply was unreadable or every item in it was invalid: those say nothing about the product and must not be remembered as "no match".

## External dependencies

- **OpenAI-compatible AI endpoint** — the only source of HSN and tax data. `Ai:Endpoint` defaults to `https://api.openai.com/v1`; the model, reasoning effort, verbosity and hosted web search are chosen by `Ai:*` configuration, and the instructions are the `SystemInstructions` constant in this repository (they used to live in an Azure AI Foundry agent). The key is read from `Ai:ApiKey`; there is no cloud identity.
- **Hosted web search** — optional (`Ai:WebSearch:Enabled`). It only works where the provider implements it. Elsewhere set it to `false`; answers then come from the model's knowledge and can be stale for GST rates.

Client libraries: `Microsoft.Extensions.AI` (`IChatClient`) and `Microsoft.Extensions.AI.OpenAI` over the official `OpenAI` SDK, pinned in the csproj. `Ai:Api` selects the Responses client (default) or the Chat Completions client. `text.verbosity` is set through an experimental `OpenAI` SDK hook (`JsonPatch` on the response text options). Every Responses request also carries `store` (`Ai:Store`, `false` by default) so the provider does not keep the product name or the answer; the field is always sent because the API stores a response when it is missing. It is not sent under `ChatCompletions`. Web search country and context size, and verbosity, are sent only when `Ai:Api=Responses`; under `ChatCompletions` with `Ai:WebSearch:Enabled=true` the request carries an empty `web_search_options` object (no country or context size), and reasoning effort is sent as `reasoning_effort`.

## Configuration

Bound in `Program.cs` from the sections `Ai`, `ApiKey`, `Cache` and `RateLimit`. Sources: `appsettings.json`, the ASP.NET Core defaults, then optional `appsettings.secrets.json` and user secrets, which `Program.cs` adds after the defaults and which therefore override environment variables. The key table is in [../README.md](../README.md#configuration).

- Rate-limit values are read once at startup; non-positive or missing values fall back to 10 permits per 60 seconds.
- `Cache:TtlDays` has no fallback and is passed directly to `IMemoryCache.Set` as a relative expiration, so it must be greater than 0.
- `Ai` options are validated at startup (`ValidateOnStart`): `Ai:Endpoint` must be an absolute http(s) URL, `Ai:ApiKey` and `Ai:Model` must be non-empty, and `Ai:ReasoningEffort`, when set, must be a valid `ReasoningEffort` name. A violation stops the host with an `OptionsValidationException` that names the key and does not contain its value. The `ApiKey`, `Cache` and `RateLimit` options are not validated.

## Container and local stack

The image (`Dockerfile`, build context = repository root) is built from the digest-pinned SDK and ASP.NET images the other APIs use, runs as a non-root user on port 8080 and defaults to `ASPNETCORE_ENVIRONMENT=Production`. It copies only `global.json` and this project, so the local `Directory.Build.props` / `Directory.Packages.props` apply. The root `.dockerignore` excludes `appsettings.secrets.json` from every build context; since `Program.cs` loads that file after environment variables, it would otherwise override the container's configuration. All secrets reach the container as environment variables. In Azure Dev the endpoint, provider key, model and shared key are Container Apps Key Vault references (`hsn-ai-endpoint`, `hsn-ai-api-key`, `hsn-ai-model`, `hsn-service-api-key`) resolved with the app's own managed identity, which may read only those four secrets. The app is internal, runs 0.25 vCPU / 0.5 GiB and at most one replica because the cache and rate-limit counters are in-process. The Merchant API is its only caller and sends one shared key, so the rate limit applies to all merchant lookups together; the Merchant API keeps its own database cache of answers, so only first-time product names reach this service.

In `docker-compose.yml` (profile `full`) the `hsn-finder` service publishes `127.0.0.1:5279`, is health-checked on `/openapi/v1.json` (served without the API key) and has no `depends_on`. It sets `Ai__ApiKey` to a placeholder when `INTELIBILL_HSN_AI_API_KEY` is unset, so the host starts (it refuses a blank key) and lookups answer `503` until a real key is supplied. The merchant API is given `HsnService__BaseUrl=http://hsn-finder:8080` and the same shared key, but does not depend on this service starting.

## Authentication and rate limiting

- One shared key, `ApiKey:Key`, compared to the `X-Api-Key` header with a length check plus `CryptographicOperations.FixedTimeEquals`. There are no users, roles or JWTs.
- A request without the header is rejected, so an unset `ApiKey:Key` rejects every request to the endpoint.
- The OpenAPI 3.2 document at `/openapi/v1.json` and the Scalar UI at `/scalar/v1` are public in every environment.
- Rate limiting is a fixed window partitioned by the `X-Api-Key` header value with no queueing. Because there is a single valid key, the limit is effectively shared by all callers. Cache hits count against the limit.

## Error handling

All controller responses use `ApiResponse<T>` (`success`, `data`, `error`). The service returns `ErrorOr<IReadOnlyList<HsnSuggestion>>` and does not throw to the controller, except that `OperationCanceledException` propagates when the caller cancels.

| Situation | Status | Body |
|---|---|---|
| Success, including no match | `200` | `ApiResponse<IReadOnlyList<HsnSuggestion>>`; `data` is `[]` for no match |
| Model reply is not a JSON array, or every item in it is invalid | `200` | `data` is `[]`; a warning is logged with the reason and the reply length, never the reply text |
| Missing body or product name | `400` | envelope, `"Product name is required."` |
| Missing or invalid API key | `401` | empty (written by the middleware) |
| Rate limit exceeded | `429` | plain text (written by the rate limiter) |
| Model call failed after retries, or any other exception in the lookup (`ai_provider_unavailable`, "AI provider is currently unavailable.") | `503` | envelope with the error description |
| Request cancelled by the caller | none | cancellation propagates; no `503` is produced |

The controller maps `ErrorType.Validation` to `400` and every other error type to `503`; the service currently produces no validation errors. Failed lookups are not cached. No response body ever contains model text other than validated codes and rates.

Logging uses the default ASP.NET Core logging providers. The service logs the product name, the reason and length of an unreadable reply, the number of dropped items, and exception details when the provider call fails. It does not log the model's reply.

## Testing

`tests/backend/hsn-finder-ai/HsnFinder.Api.Tests` (xUnit, `Microsoft.AspNetCore.Mvc.Testing`) runs with `dotnet test src/backend/hsn-finder-ai/Sankra.HsnFinder.sln`, which the CI workflow (`.github/workflows/hsn-finder-ai-ci.yml`) also does. It covers:

- `HsnReplyParser`: the five example replies in the prompt, replies that are not a JSON array (prose, wrapped, fenced, truncated, an object), each `hsn_number` and `gst_rate` rule, mixed valid and invalid items, repeated pairs.
- `HsnLookupService`: the pairs in model order, empty and unreadable replies (the first cached, the second not), the versioned cache key, the exact system prompt (compared with `ExpectedSystemPrompt.txt`) and the user message, that the reply text is not logged, retries, `ai_provider_unavailable`, and cancellation, using a `FakeChatClient`.
- `AiChatOptionsFactory`, and the real OpenAI client against a stubbed HTTP handler (request shape for the Responses API, including `store: false` by default and `store: true` when `Ai:Store` is on).
- `AddAiChatClient` validation (missing key, model, bad endpoint, bad reasoning effort) and the singleton registration.
- `POST /api/hsn` through `WebApplicationFactory<Program>` with the chat client replaced: `401`, `200` with pairs, `200` with an empty list for an empty or unreadable reply, `400`, `503`, and a host that fails to start without `Ai:Model`. The `ChatCompletions` request shape is checked against a stubbed HTTP transport (the DI registration has no transport seam, so that test builds the client the same way as the wire test). The endpoint tests override the whole `AiSettings` object (endpoint, key, model, API, reasoning effort, verbosity, store, web search), `CacheSettings.TtlDays` and `ApiKeySettings.Key` after all configuration sources, so a developer's local `appsettings.secrets.json` or user secrets cannot change them.

No test makes a network call.

## Constraints

- The cache is in-process: it is lost on restart and not shared between instances. The same applies to rate-limit counters.
- The `OpenAI` SDK has its own built-in retries. They stack with the service's Polly retry (2 retries, exponential), so a failing provider can be called more than 3 times per lookup.
- An uncached lookup takes several seconds (a live run with a reasoning model and web search took about 6 to 9 seconds); cache hits are immediate.
- Answers come from an AI model. The service checks only their format (digit count, rate syntax); it does not validate HSN codes or GST rates against any reference data.
- Parsing is strict by design. A model that adds anything around the array (for example inline citations when hosted web search is on) gets an empty result; the warning log's reason (`not_json`) shows it.
- Package versions live in the csproj; the local `Directory.Build.props` / `Directory.Packages.props` keep the root build settings and Central Package Management out. Do not add this service's packages to the root `Directory.Packages.props`. Its projects are also listed in the root `Intelibill.slnx` and the merchant `src/backend/intelibill/Intelibill.slnx` (`ProjectBoundaryAssertions` checks both), but they build with these local settings, not the root ones.
