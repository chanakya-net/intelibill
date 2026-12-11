# Admin Web Architecture

Scope: the licensing Admin Angular app in `src/frontend/licensing/` (Angular project `ADMIN`, "InteliBill Provider
Console"). Other projects and domain rules are linked, not restated:

- [Shared web packages](../../shared/architecture_doc/architecture.md)
- [Licensing backend](../../../backend/licensing/architecture_doc/architecture.md)
- [Licensing feature rules](../../../../docs/licensing-feature-rules.md)
- [Merchant web app](../../intelibill/architecture_doc/architecture.md)

Scripts and runtime setup live in the [README](../README.md).

## Structure and bootstrap

- Components use selector prefix `adm-`. All routes are lazy `loadComponent` entries declared inline in
  `src/app/app.config.ts` (`paramsInheritanceStrategy: 'emptyOnly'`, wildcard `**` redirecting to `''`).
- Feature folders under `src/app/features/` hold page components, `*-api.service.ts` `HttpClient` wrappers, optional
  `*-drafts.ts` durable operation stores, and co-located `*.spec.ts` tests.
- `app.config.ts` binds `{ provide: IB_THEME_APP_ID, useValue: 'licensing' }` (`@intelibill/ui/theme`),
  `{ provide: SESSION_PORT, useExisting: AdminSessionService }` (`@intelibill/api`), `AdminTranslocoLoader` across all
  nine locales, and the sole HTTP interceptor `adminSessionInterceptor`.
- Root `App` (`src/app/app.ts`) mounts `<ib-form-section-styles />` and shared overlay hosts once, rendering either the
  authenticated **Console shell** or the public **Auth shell** (`/auth/*`). `console-navigation.ts` and
  `console-workspaces.ts` filter navigation, overview workspaces, and command-palette entries by session capabilities;
  `requireAdminSession` and backend endpoints enforce authorization independently.
- PrimeNG, `@primeuix/themes`, and PrimeIcons are banned across the workspace because PrimeNG's commercial PrimeUI
  License is incompatible with `AGPL-3.0-only` (see
  [shared web architecture](../../shared/architecture_doc/architecture.md)).

## Authentication and session flow

### Cookie-only session model

The browser holds no access or refresh token in JavaScript-reachable storage. The session lives in `HttpOnly` cookies;
`AdminSessionService` (`features/auth/admin-session.service.ts`) reads `GET /api/admin/auth/session` (`{ capabilities,
adminId, sessionId, accessExpiresAt }`) and exposes read-only signals (`state`, `capabilities`, `notice`,
`signOutNotice`, `sessionId`, `adminId`):

- `check(explicit)` resolves to `active`, `ended`, or `uncertain`. Network errors, `408`, `429`, and `5xx` resolve to
  `uncertain` rather than signing the operator out; `requireAdminSession` redirects to `/auth/sign-in` only on `ended`
  so pages can offer an explicit retry on `uncertain`.
- A successful check schedules a local timer for `accessExpiresAt` that clears grants and sets `notice` to `expired`.
  **There is no background renewal**: renewing without operator action would defeat the server's idle limit.

### Sign-in, MFA, enrollment and fragment stripping

- **Sign-in (`auth/sign-in`)**: fetches a CSRF token from `GET /api/admin/auth/sign-in/context`, clears password and
  OTP fields before sending `POST /api/admin/auth/sign-in` with `X-Admin-CSRF` via `AdminRefreshCoordinator.signIn`,
  and navigates only to `/` or a validated relative `returnTo` path (must start with `/`, rejecting `//`, `/\`,
  protocols, and `/auth/*`).
- **Bootstrap and recovery (`auth/bootstrap`, `auth/recovery`, `security/recovery`)**: enrollment writes send
  `X-Bootstrap-CSRF`; recovery redemption (`recovery/{code|reset|continue}`) sends `X-Admin-CSRF` before advancing to
  `auth/mfa-enrollment`.
- **Invitation fragment stripping (`auth/invitation`)**: reads the single-use invitation token from `location.hash`,
  immediately replaces the URL bar with `/auth/invitation`, and submits the token strictly in a `POST` body.
- **Authenticator enrollment (`auth/mfa-enrollment`)**: renders `otpauthUri` strictly client-side as an SVG QR code and
  wipes the setup secret, URI, recovery codes, and enrollment token on verification, error, and `pagehide`.

### Interceptor and cross-tab coordination

`adminSessionInterceptor` intercepts `/api/admin/(auth/session|invitations|access|audit|sessions|recovery|users)`:

1. Fails fast with synthetic `401` (`AdminSessionChangedError`) when a sign-out intent is recorded.
2. On `401`, asks `AdminRefreshCoordinator` to renew and retries once under a shared lock.
3. Marks the session `ended` on rejected renewal or second `401`, or `uncertain` (status `0`) when renewal outcome is
   indeterminate, and drops responses whose session generation changed in flight.

`AdminRefreshCoordinator` (`core/auth/admin-refresh-coordinator.ts`) serializes cookie mutations across tabs using the
Web Locks API (`intelibill-admin-session-renewal`; missing Web Locks degrades outcomes to unknown), coordination-only
metadata in `localStorage` (`intelibill.admin.session-coordination.v1`, never credentials), and a dedicated
`HttpBackend` client bypassing the interceptor. Unconfirmed sign-outs remain retryable, and sibling tabs redirect to
`/auth/sign-in` on `storage` sign-out events.

## State and durable operation drafts

There is no global store:

- **Signals and URL state**: component/service signals hold view state; `AdminSessionService` is the sole app-wide
  state. Catalogue publication and retirement pin active operation keys in `publication` / `retirement` query
  parameters via `Location.replaceState`.
- **Pre-send durable `operationKey` drafts**: mutating commands persist their `operationKey` and payload before sending
  so reloads, sibling tabs, or lost responses resume the exact operation:
  - IndexedDB (`durability: 'strict'`, `intelibill.admin.*` databases, revision compare-and-set): `PaymentDraftStore`
    and subclasses for manual payments, payment reviews, refund approvals, coverage exceptions, and billing documents,
    plus stores for suspensions, reopenings, and trial extensions.
  - `localStorage` (`intelibill.admin.complimentary-grant.v1.*`) for complimentary grants and `sessionStorage`
    (`catalogue.retirement.*`) for plan retirement.
  Drafts are keyed and verified by `adminId` (plus account and order where applicable).

## API access, live feeds and purpose-scoped lookups

- **Same-origin `/api/admin` only**: no environment file or configurable API base URL exists. Mutating calls fetch a
  CSRF token first (`X-Admin-CSRF` or `X-Bootstrap-CSRF`), and account-scoped operational calls attach
  `X-Admin-Session`. Error codes are extracted via `problemCode` (`@intelibill/api`).
- **Attention-queue revalidation**: direct links from access attention revalidate the target item in the selected
  account, retrying a transient `503` once while surfacing authority failures immediately.
- **Purpose-scoped POST lookups**: registered-shop (`/registered-shops`) and billing-record (account/order) pickers
  resolve labels and pages through CSRF- and session-bound `POST` lookup endpoints rather than broad directory dumps,
  keeping canonical IDs separate from display text and invalidating in-flight reads when parent scope, session, or
  grants change. If another operator supersedes an invoice version under review, the billing-document editor retains
  entered metadata and file bytes, clears prior confirmation, and requires review against the new version.
- **Session-bound SignalR feeds**: open registered-shop and finance views subscribe over `/api/admin/live/` (sharing one
  `/api/admin/live/finance` socket per tab). Change notices and reconnects re-run permission-checked HTTP reads
  preserving active filters and loaded page depth; session revocation clears protected selections and results.

## Styling, theme and i18n

- `src/styles.css` loads shared `@intelibill/ui/styles/{fonts,tokens,base}.css`, CDK overlay CSS, Tailwind, and
  `src/app/core/ui/workspace-*.css`, aliasing `--adm-*` to `--ib-*` inside the `ib-base` and `ib-kit` layers; font
  assets copy from `node_modules/@intelibill/ui/fonts` to `/fonts`.
- `IbThemeService` (`IB_THEME_APP_ID = 'licensing'`) stores the palette under `intelibill.licensing.palette.v1`
  (isolated from Merchant's `intelibill.merchant.palette.v1`) alongside the shared mode key `intelibill.theme.v1`, and
  `src/index.html` runs `ib-theme-startup.v1.js` before bootstrap for flash-free first paint.
- Copy is localized across nine locales in `src/assets/i18n/` (`admin-i18n.spec.ts` enforces key and placeholder
  parity), and `injectAdminLanguage()` drives `<html lang>` and `formatZonedInstant` UTC/IST rendering without
  re-querying the API.

## Runtime server and security invariants

`server.mjs` (`createAdminServer`, `parseApiOrigin`):

- **Strict proxy allow-lists**: forwards HTTP requests only under `/api/admin` and WebSocket upgrades only on explicit
  registered-shop and finance SignalR routes under `/api/admin/live/`. Rejects backslashes, dot segments, and encoded
  separators (`%2e`, `%2f`, `%5c`), verifies the resolved upstream stays on `API_ORIGIN`, and returns `404` for any
  other `/api` or `/hubs` path.
- **Origin pinning and forwarding**: `API_ORIGIN` must be a bare `http(s)` origin or startup throws. When
  `ADMIN_PUBLIC_ORIGIN` is set (e.g., private ingress routing on `Host`), HTTP and WebSocket proxy requests require
  that public host while preserving the browser `Origin` for API validation. Strip hop-by-hop headers, enforce a 15 s
  upstream timeout, and answer upstream failures with an empty `502`.
- **Caching and response headers**: proxied and error responses always set `Cache-Control: no-store` (dropping upstream
  cache headers); HTML is `no-cache`; static assets are `public, max-age=3600` (`GET`/`HEAD` only, confined to web
  root). Every response sets `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, and
  `Referrer-Policy: no-referrer`.
- **Browser invariants**: zero tokens in JS storage, zero service workers (asserted by release tests), and all
  credentials/secrets cleared after submission and sent only in `POST` bodies.

## Tests

- **Unit** (`bun run test --watch=false`): Vitest specs beside `src/app/**`, using
  `core/auth/admin-browser-coordination.testing.ts` to stub `localStorage` and `navigator.locks`.
- **Runtime server** (`node --test src/frontend/licensing/tests/server.test.mjs`): tests `createAdminServer` against a
  temp web root and stub upstream.
- **Release** (`bun run audit:release`): Chromium Playwright specs in `tests/release/` against `dist/ADMIN/browser`
  (`Asia/Kolkata`, `en-IN`), including dual-bundle cross-app palette storage isolation via
  `tests/release/appearance-profile.fixture.ts`.
