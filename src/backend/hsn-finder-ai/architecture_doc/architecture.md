# intelliBill GST Info Finder Architecture

Scope: `src/backend/hsn-finder-ai/`. Commands and configuration traps: [README](../README.md).

## Non-obvious surfaces and traps

- **No `/health` endpoint**: container probes check TCP port connectivity, and the local Docker stack checks `/openapi/v1.json` (`/scalar/v1` is also anonymous). `429` rate-limit responses return a plain-text body.
- **Prompt-injection & bare-JSON-array boundary**: the untrusted product name is sent exclusively in the user message (never interpolated into `HsnSystemPrompt`). The model's entire reply must be a bare JSON array — markdown fences, prose, citations, or truncated output return `200 []`, are never cached, and never log raw model text (genuine empty `"no match"` arrays *are* cached).
- **Single-replica in-memory state**: HSN/GSTIN caches and fixed-window rate-limit counters live in process memory and reset on restart.
- **Shared merchant rate-limit bucket**: the merchant API authenticates with one shared `X-Api-Key`, so all merchant lookups share a single rate-limit bucket and cache hits still consume budget.
- **Stacked OpenAI SDK retries**: the OpenAI client SDK performs its own retries underneath `HsnLookupService`'s retry policy, multiplying upstream attempts when a provider fails.
- **Test isolation**: `HsnFinder.Api.Tests` overrides every setting in `WebApplicationFactory` so local `appsettings.secrets.json` or `dotnet user-secrets` cannot leak into tests.
