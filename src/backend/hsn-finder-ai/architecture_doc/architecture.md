# intelliBill GST Info Finder Architecture

Scope: `src/backend/hsn-finder-ai/`. Commands and configuration: [README](../README.md). Merchant API integration: [merchant architecture doc](../../intelibill/architecture_doc/architecture.md#integrations).

## Surfaces and probes

- **No health endpoint**: the service exposes no `/health` route. Container probes check TCP port connectivity, and the local Docker stack checks `/openapi/v1.json` (`/scalar/v1` is also anonymous).
- **Shared-key auth and rate limits**: both `POST /api/hsn` and `GET /api/v1/gst/{gstin}` verify `X-Api-Key` against `ApiKey:Key` in constant time (an unset key rejects every request) and enforce separate fixed-window rate limits (`429` returns a plain-text body).

## Security and parsing invariants

- **Prompt-injection boundary**: the product name is untrusted data, sent exclusively in the user message and never interpolated into `HsnSystemPrompt`.
- **Strict JSON array reply parsing**: the model's entire reply must be a single JSON array. Nothing is extracted from surrounding prose, markdown code fences, citations, or truncated output; invalid items are dropped while preserving order, and an unreadable or citation-wrapped reply returns `200` with an empty list. No raw model text ever reaches callers or logs.
- **Selective HSN caching**: valid model replies (including genuine empty `"no match"` arrays) are cached under a schema-versioned key; unreadable replies, replies whose items were all dropped, and failed calls are never cached.
- **GST lookup safety and caching**: upstream calls use fixed HTTPS origins, reject redirects, enforce bounded timeouts and response sizes, send no automatic retries, verify the returned record's GSTIN matches the requested GSTIN (`502` on mismatch), and scrub GSTINs, keys, and bodies from failure logs. Completed normalized GSTIN lookups are cached in process for 24 hours (LRU-bounded to 100 entries and 32 MiB; `refresh=true` bypasses and replaces the entry; `202` pending responses and errors are never cached) while HTTP responses carry `Cache-Control: no-store`.
- **Provider privacy and fail-closed startup**: Responses API calls send `store: false`. Startup validation failures never echo secret or setting values. Cancelled client requests are neither retried nor mapped to `503`.

## Constraints

- **Single replica**: caches and rate-limit counters live in process memory and reset on restart.
- **Shared caller budget**: the merchant API authenticates with one shared key, so all merchant lookups share a single rate-limit bucket and cache hits still consume budget.
- **Stacked OpenAI SDK retries**: the OpenAI client SDK performs its own retries underneath `HsnLookupService`'s retry policy, so a failing upstream provider can receive multiplied attempts per lookup.
- **Format-only model validation**: HSN codes and GST rates come from a generative model; the parser validates format (`4`/`6`/`8`-digit HSN and `<rate>%`), not statutory accuracy.

## Tests

`tests/backend/hsn-finder-ai/HsnFinder.Api.Tests` stubs both the AI and GST HTTP transports and overrides every setting in `WebApplicationFactory` so local `appsettings.secrets.json` or user secrets cannot leak into test runs.
