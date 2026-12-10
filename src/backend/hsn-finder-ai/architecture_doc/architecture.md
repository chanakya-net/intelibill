# intelliBill GST Info Finder Architecture

This document covers the service in `src/backend/hsn-finder-ai/`. Commands, configuration and deployment are in the
[README](../README.md). How the merchant API uses it is in the
[merchant architecture doc](../../intelibill/architecture_doc/architecture.md#integrations).

## Purpose

The service looks up HSN codes and GST registrations. For HSN, it turns a product name into possible
classifications and their GST rates using an OpenAI-compatible model, optionally with hosted web search. The
merchant API calls it on a cache miss.

GST registration lookup sends a GSTIN directly to the selected GST provider. The response contains a stable set of
registration fields and the provider's record. The service has no database.

The container's .NET runtime is pinned by digest and refreshed with the other backend images so runtime
security fixes reach the service independently of NuGet package updates.

## Components

| Component | Responsibility |
|---|---|
| `HsnController` | Validates product lookups and maps results to the response envelope. |
| `GstController` | Validates GSTIN lookups and maps results to HTTP responses. |
| `IGstRegistrationProvider` | Abstraction for GST registration lookup. Dependency injection selects the configured adapter. |
| `IndiaCosGstProvider`, `GstinApiGstProvider` | Apply provider-specific auth, request paths and response mappings. |
| `GstProviderHttpClient` | Runs bounded HTTPS requests, maps upstream failures and retains retry timing. |
| `GstLookupService` | Reuses completed registrations and coordinates concurrent ordinary lookups for the same GSTIN. |
| `GstRegistrationCache` | Holds up to 100 completed registrations in process, with a 32 MiB payload budget. |
| `HsnLookupService` | Cache lookup, the model call under a retry policy, and the cache write. |
| `HsnSystemPrompt` | The instructions sent to the model, kept as one constant. |
| `HsnReplyParser` | Strict reading of the model's reply. |
| `AiChatOptionsFactory`, `AddAiChatClient` | Build the model client and per-call options from the `Ai` settings, and validate them at startup. |
| `ApiKeyMiddleware` | Shared-key check. |

## Surfaces

| Surface | Path | Authentication |
|---|---|---|
| HSN lookup | `POST /api/hsn` | `X-Api-Key` must equal `ApiKey:Key`. Uses the HSN rate limit. |
| GST registration lookup | `GET /api/v1/gst/{gstin}` | Uses the same shared key and its own rate-limit window. |
| API reference | `/openapi/v1.json`, `/scalar/v1` | None |

There is no health endpoint; probes check that the port accepts connections, and the local stack uses the OpenAPI
document.

## HSN lookup contract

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

## GST registration lookup contract

The route accepts a standard 15-character GSTIN in either case. `refresh=true` asks IndiaCos to refresh its
record subject to its freshness window. GstinApi already uses its live profile lookup for each request.

A successful response uses `{ "success": true, "data": { ... }, "error": null }`. The stable fields within
`data` are `gstin`, `legalName`, `tradeName`, `pan`, `status`, `taxpayerType`, `constitution`,
`registrationDate`, `cancellationDate`, `stateJurisdiction`, `centreJurisdiction`, `natureOfBusiness`,
`eInvoiceEnabled` and `address`. When available, `address` contains `full`, `city`, `district`, `state`,
`stateCode` and `pincode`. Missing optional values are null. `provider` identifies the adapter and
`sourceDetails` holds the provider-specific registration JSON. `isTestData` identifies a synthetic sample
returned by a provider.

| Status | When |
|---|---|
| 200 | Registration returned. |
| 202 | The upstream record is pending. Use the `Retry-After` header. |
| 400 | Invalid GSTIN or refresh value. |
| 401 | Missing or incorrect shared service key. |
| 404 | The provider could not find the registration. |
| 429 | The local GST lookup rate limit was exceeded. The response is plain text. |
| 502 | The provider returned malformed JSON or a response for a different GSTIN. |
| 503 | The provider is unconfigured or unavailable, has exhausted its credits, or refused the request. |

The provider client checks that a successful response matches the requested GSTIN. It logs operational failures
without recording GSTINs, API keys or response bodies. It uses fixed HTTPS origins, rejects redirects, and
sets a 30-second timeout and a 4 MiB response limit. The service keeps successful responses by normalized
GSTIN for 24 hours and evicts the least recently used entries when it reaches either cache limit. Requests with
`refresh=true` bypass the cache and replace it on success. Pending responses and failures are never cached.
The cache starts empty on restart, while HTTP responses retain `Cache-Control: no-store`. The service sends no
automatic provider retry.

To add another provider, implement `IGstRegistrationProvider`, map its registration to `GstRegistration`, and
register it in `AddGstLookup`. Keep provider-only fields in `sourceDetails` and cover the adapter with the same
endpoint contract tests.

## HSN lookup rules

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

## HSN lookup constraints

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

GST endpoint tests stub the provider HTTP transport and exercise both provider selections through the real route.
They verify the shared key, stable registration fields, provider-specific data, refresh, status and retry-header
mapping, invalid records, and independent HSN and GST rate limits.

The main Build workflow compiles the API and test project through `Intelibill.slnx`. Changes to either project
select the HSN Finder backend suite on pull requests and pushes to `main`. Its result goes through the same
validation gate as the other backend suites before image publication.
