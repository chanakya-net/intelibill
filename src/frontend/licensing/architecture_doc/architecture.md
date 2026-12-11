# Admin Web Architecture

Scope: `src/frontend/licensing/` (Angular project `ADMIN`, "InteliBill Provider Console"). Commands and runtime env vars: [README](../README.md). Peers: [shared web packages](../../shared/architecture_doc/architecture.md) and [licensing backend](../../../backend/licensing/architecture_doc/architecture.md).

## Session, cross-tab, and state invariants

- **Cookie-only session & no background renewal**: the browser stores zero tokens in JavaScript-reachable storage and registers **zero service workers** (enforced by release specs). `AdminSessionService` reads `HttpOnly` cookie session state from `GET /api/admin/auth/session` and schedules a local expiry timer at `accessExpiresAt` without background renewal (which would defeat the server's idle timeout).
- **`uncertain` vs `ended` session failure handling**: network errors, `408`, `429`, and `5xx` resolve session checks and failed renewals to `uncertain` rather than signing the operator out; `requireAdminSession` redirects to `/auth/sign-in` only on `ended` so operators can retry transient failures in place.
- **Cross-tab cookie serialization (`AdminRefreshCoordinator`)**: serializes sign-in, `401` renewal, and sign-out cookie mutations across tabs under Web Lock `intelibill-admin-session-renewal` using a dedicated `HttpBackend` client (bypassing `adminSessionInterceptor`) and non-credential coordination metadata in `localStorage` (`intelibill.admin.session-coordination.v1`).
- **Secret hygiene & fragment stripping**: single-use invitation tokens in `location.hash` are stripped immediately via URL replacement before `POST` submission; passwords, OTPs, and client-rendered SVG `otpauthUri` / recovery secrets are wiped on submit, error, and `pagehide`.
- **Pre-send durable `operationKey` drafts**: mutating workflows persist their `operationKey` and payload (keyed by `adminId`, plus account/order where applicable) in IndexedDB, `localStorage`, or `sessionStorage` before sending so reloads, lost responses, and sibling tabs resume the identical operation.

## API proxy and lookup boundaries

- **Purpose-scoped `POST` lookups**: registered-shop and billing-record pickers query CSRF- (`X-Admin-CSRF` / `X-Bootstrap-CSRF`) and `X-Admin-Session`-bound `POST` lookup endpoints rather than directory dumps, invalidating in-flight reads on scope, session, or capability changes.
- **Strict `server.mjs` proxy boundary**: forwards HTTP requests only under `/api/admin` and WebSocket upgrades only on explicit SignalR paths under `/api/admin/live/` (rejecting dot segments, backslashes, encoded separators `%2e`/`%2f`/`%5c`, and returning `404` on any other `/api` or `/hubs` path). When `ADMIN_PUBLIC_ORIGIN` is set (private ingress routing on `Host`), proxy calls require that public host while preserving browser `Origin` for API CSRF checks, and always respond with `Cache-Control: no-store`.
- **Isolated palette storage**: `IB_THEME_APP_ID = 'licensing'` stores the console palette under `intelibill.licensing.palette.v1`, isolated from Merchant's `intelibill.merchant.palette.v1` ([shared web architecture](../../shared/architecture_doc/architecture.md)).
