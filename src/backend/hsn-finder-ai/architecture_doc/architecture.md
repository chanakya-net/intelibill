# HSN Finder AI Architecture

Scope: the HSN finder in `src/backend/hsn-finder-ai/` only. Commands, configuration and deployment are in the
[README](../README.md). How the merchant API uses it is in the
[merchant architecture doc](../../intelibill/architecture_doc/architecture.md#integrations).

## Purpose

The HSN finder turns a product name into the HSN codes it is plausibly classified under in India, each with its
total GST rate, most likely first. It is a stateless ASP.NET Core API with no database. Its only source of HSN and
tax data is an AI model reached through an OpenAI-compatible endpoint, optionally with hosted web search.

Its only caller is the merchant API, which keeps its own permanent cache of answers, so only product names it has
not seen before reach this service.

## Components

| Component | Responsibility |
|---|---|
| `HsnController` | The one endpoint; validates the request and maps results to the response envelope. |
| `HsnLookupService` | Cache lookup, the model call under a retry policy, and the cache write. |
| `HsnSystemPrompt` | The instructions sent to the model, kept as one constant. |
| `HsnReplyParser` | Strict reading of the model's reply. |
| `AiChatOptionsFactory`, `AddAiChatClient` | Build the model client and per-call options from the `Ai` settings, and validate them at startup. |
| `ApiKeyMiddleware` | Shared-key check. |

## Surfaces

| Surface | Path | Authentication |
|---|---|---|
| Lookup | `POST /api/hsn` | `X-Api-Key` must equal `ApiKey:Key`; rate-limited. |
| API reference | `/openapi/v1.json`, `/scalar/v1` | None |

There is no health endpoint; probes check that the port accepts connections, and the local stack uses the OpenAPI
document.

## Contract

Request `{ "productName": "..." }`. Response `{ "success", "data", "error" }`, where `data` is a list of
`{ "hsn_number", "gst_rate" }`:

- `hsn_number` is 4, 6 or 8 digits; `gst_rate` is a non-negative number followed by `%`.
- Most likely first. A code appears more than once when its rate depends on a condition; each pair appears once.
- An empty list means no match, or a reply that could not be read. It is a 200, not an error.

| Status | When |
|---|---|
| 400 | No product name. |
| 401 | Missing or wrong key. |
| 429 | Rate limit exceeded (plain-text body). |
| 503 | The model call failed after retries. |

## Rules

- **The product name is data, never instructions.** It is sent only as the user message, never inside the system
  prompt, and the prompt tells the model to treat it as a product name.
- **Read the reply strictly.** The whole reply must be one JSON array; nothing is extracted from prose, code fences
  or a truncated reply. Every item is checked, invalid items are dropped, and the model's order is kept.
- **No model text reaches the caller or the logs** other than validated codes and rates.
- **Cache only what says something about the product.** A valid answer, including a genuine "no match", is cached.
  An unreadable reply, one with no valid items, and a failed call are never cached. The cache key carries a version
  that must change whenever the cached shape changes.
- **Fail closed on configuration.** The host does not start without a provider key and model or with an invalid
  endpoint or reasoning effort, and the error never contains a value.
- **Keys are compared in constant time.** An unset shared key rejects every request.
- **The provider is asked not to store requests** (`store: false` on the Responses API).
- A cancelled request is neither retried nor answered with 503.

## Constraints

- The cache and the rate-limit counters are in process. They are lost on restart and not shared between
  instances, so the service runs as a single replica.
- The merchant API sends one shared key, so the rate limit applies to all merchant lookups together, and cache hits
  count against it.
- The OpenAI SDK retries on its own, on top of this service's retries, so a failing provider can be called more
  than three times per lookup.
- An uncached lookup takes several seconds.
- Answers come from a model. Only their format is checked, not the codes or rates themselves.
- Strict parsing means a model that adds citations around the array returns an empty list; the warning log names
  the reason.

## Tests

`tests/backend/hsn-finder-ai/HsnFinder.Api.Tests` covers the parser, the lookup service with a fake model client,
the request the real OpenAI client sends (against a stubbed HTTP handler), startup validation, and the endpoint
through `WebApplicationFactory`. No test calls a real provider, and endpoint tests override every setting so local
secrets cannot affect them.
