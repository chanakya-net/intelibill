# Licensing Service Architecture

Scope: `src/backend/licensing/` only. Peers and runbooks:
[merchant backend](../../intelibill/architecture_doc/architecture.md),
[shared libraries](../../shared/architecture_doc/architecture.md),
[admin web](../../../frontend/licensing/architecture_doc/architecture.md),
[infrastructure](../../../../.tofu/architecture_doc/architecture.md), and
[README](../README.md).

## Purpose and boundaries

Separately deployed ASP.NET Core API with its own PostgreSQL database owning: provider administrator identities, MFA, sessions, capabilities, and audit; billing accounts, members, and shop affiliations; plan catalogue and trial policy; subscription terms (`Paid`, `Trial`, `Complimentary`, `Temporary`), capacity changes, cancellation, suspension, closure, and reopening; checkout orders, gateway/manual payments, refunds, and billing documents; and signed entitlement delivery to the merchant API.

Callers are the admin web (`/api/admin/**`), the merchant API (`/internal/licensing/v1/**`), and payment gateways (`/api/payments/webhooks/{provider}`) — merchant end users never call licensing directly. Shop affiliations and trials start only from signed merchant owner decisions; the merchant reads only the published catalogue; licensing issues no offline permits (recording only signed merchant device observations).

## HTTP controllers, request gates, and Wolverine

Every business route is an MVC controller action (`BusinessRouteDeclarationTests`) dispatching in-process via `IMessageBus.InvokeAsync<ErrorOr<T>>` (`AddInteliBillWolverine` registers no transport, message store, retry policy, or transactional middleware; `codegen` is the only JasperFx CLI command accepted so startup failures print only `Licensing host failed (<type>).`). Route inventory, bad-input, and wire goldens under `tests/backend/licensing/integration/` pin exact statuses, headers, and bytes and must never be re-recorded to make a breaking change pass.

- **Controller rules (`LicensingControllerConventionsTests`)**:
  - Sealed `ControllerBase` classes, never `[ApiController]`, injecting no stores directly (gates needing pre-dispatch reads — `BootstrapRequestGate`, `MfaEnrollmentGate`, `InvitationRequestGate` — own those reads). Route templates omit a leading `/` in diagnostics and spans.
  - Explicit parameter sources (`[FromRoute]`, `[FromQuery]`, `[FromHeader]`, or `[FromBody]` with `[Consumes("application/json")]`); actions performing bounded/signed raw-body reads bind **zero MVC parameters** (`MerchantDelegationRequest`, `SignedJsonBody`, `PrivateIntegrationRequest` on `EntitlementMerchantEventsController` and `ShopRegistrationController`, `GatewayWebhookController`, `BillingContactVerificationController`).
  - Every route carries a named authorization policy unless listed in `licensing-route-protocols.tsv` (`LicensingRouteAuthorizationTests`). `[LocalOnly]` strips Development/Testing simulator actions from the MVC application model in all other environments (`LocalOnlyActionTests`).
  - **`InvitationRequestGate` 403 audit ordering**: request gates (origin/CSRF, capability audit, proof binding, body limits) run in the controller action *before* Wolverine dispatch — **except** invitation management actions, which must dispatch `AuthorizeInvitationManagementQuery` *before* `InvitationRequestGate`. Running the gate first changes which `403` wins and which audit reason is recorded.
  - **Distinct problem families**: `LicensingProblems.Problem` (provider console; request trace ID; unlisted error kinds map to `400`) and `LicensingProblems.MerchantFailure` / `MerchantProblem` (merchant-facing; `SafeTraceId`; unlisted error kinds map to `503`) intentionally differ and must not be merged.
- **Minimal-API bad-input & validation parity**:
  - `AddLicensingControllers` and `MinimalApiBindingParityFilter` reproduce Minimal API binding rather than MVC defaults: invariant culture, case-sensitive enums, repeated or empty values fail, no form binding or MVC model validation, empty `400` on binding error (`415` on unsupported media type, or `BadHttpRequestException` when `ThrowOnBadRequest` is active in `Development`), and 64-level JSON depth.
  - **No pre-handler FluentValidation**: no dispatched message registers a FluentValidation validator (`ValidatedMessageTypesTests`), because Wolverine runs validators before handlers — handlers validate input *after* authority checks so unauthorized callers with invalid bodies still receive the authority refusal.
  - **Disconnect cancellation**: actions pass either `RequestAborted` (checkout creation and refund requests abort cleanly before recording their operation key) or `CancellationToken.None` (invoice uploads still commit and replay) per route contract (`WriteAfterDisconnectTests`).
- **Wolverine handler & DI traps (`WolverineHandlerGraphTests`)**:
  - Dispatched messages (`record`s overriding `ToString()` whenever carrying callers, proofs, or payloads) map 1:1 to `public sealed *Handler` classes in `Licensing.Application` (`Licensing.Application` references no Wolverine types). Non-dispatched workflows are named `*Operation` and never expose a `Handle` method.
  - Wolverine constructs handlers inside its own message DI scope (never the HTTP request scope):
    1. **Keyed services are ignored**: never inject keyed `TimeProvider` directly; inject typed wrappers (`ApplicationClock`, `SubscriptionStatusClocks`, `BillingLookupClock`, `TrialDeliveryClock`, `CheckoutClock`).
    2. **Singletons are resolved once into generated code**: inject scoped wrappers around singletons (`ReportingCursors`, `InvoiceIssuanceTargets`, `AdminCredentialSecrets`, `AdminInvitationMail`).
    3. **Concrete public types registered by type are self-constructed by Wolverine**: register concrete collaborators via a factory delegate (or behind an Application interface port).

## Surfaces

| Surface | Prefix | Admission |
| --- | --- | --- |
| Provider console | `/api/admin/**` | `ProviderSession` host-only cookie verified against PostgreSQL on every request (`BootstrapEnrollment` for pending MFA; `ProviderLocalFixture` refused outside `Development`/`Testing`). |
| Provider live hints | `/api/admin/live/{finance,registered-shops}` | `ProviderSession` plus matching capability, rechecked while connected. |
| Merchant delegation | `/internal/licensing/v1/customer/**` | `MerchantBillingDelegation` single-use RS256 assertion (`no-store` responses). |
| Merchant events & hints | `/internal/licensing/v1/**` | `AllowAnonymous` actions/hub verifying signed service assertions over path and body before decoding. |
| Gateway webhooks | `/api/payments/webhooks/{provider}` | `AllowAnonymous`; adapter verifies gateway signature on bounded 64 KiB raw body. |
| Billing contact proof | `/billing-contact/verify` | Anonymous, gated by a global PostgreSQL rate budget. |
| Probes | `/health/live`, `/health/ready` | Anonymous (`/health/ready` fails if runtime DB login holds schema/role authority). |

## Rules for every workflow

- **Lock orders**:
  - Domain writes execute under the billing-account lock plus any involved shop's trial or coverage lock; all eligibility, membership, and state transitions are decided in application code under those locks.
  - **Provider authority lock-order exception**: `CoverageAdminAuthority`, `ReopeningAuthority`, `SuspensionAuthority`, `TrialExtensionAuthority`, and `ComplimentaryGrantAuthority` call `LockProviderAndAuthorizeAsync`, which acquires **provider identity and session locks before any billing-account lock**. Always preserve `provider identity/session → billing account` lock ordering when combining provider authorization with account locks.
- **No network I/O inside SQL transactions**: gateway, merchant API, and SMTP calls never run inside an open database transaction; external results are re-verified under locks before mutation.
- **Operation keys, immutable evidence, and pinned payments**: provider mutations carry operation keys for replay recovery; payment confirmations, audit events (`provider_audit_events`), and catalogue history are append-only; payment attempts and refunds stay pinned to one provider profile (holding config references, never raw secrets); permanent `ACC`/`ORD`/`PAY`/`MAN`/`RCT` references freeze labels at issuance.
- **Plan-switch cutover**: quotes freeze both package prices, prior paid interval, and unused credit; fulfilment binds successor to predecessor, records a single coverage cutover instant under the account lock, and allocates credit against funding receipts (reducing refundable balances). Late payment verifications arriving after quote expiry or predecessor end route funds to review without altering old coverage.
- **Error catalogue**: all expected refusals live in `Licensing.Application/Common/Errors/` (`Errors.<Group>.<Name>`); frozen legacy multi-message codes in `LicensingErrorCatalogueTests` must never grow.

## Persistence

- **Shared primitives & physical-session SMTP lock**: row-lock tags (`RowLockCommandInterceptor.Instance`), transaction-local RLS session settings (`LicensingRlsScope` / `set_config(..., true)`), `SingleValueQuery`, `StatementWriteContext`, and `PostgresJsonFunctions` follow [shared PostgreSQL persistence](../../shared/architecture_doc/architecture.md#postgresql-persistence). **Exception**: the account SMTP pin holds a **physical-session lock** across its `Sending` commit — a transaction-local lock cannot replace that boundary.
- **Schema & SQL policy**: `Baseline` migration's `Down` throws (recreate DB instead of reverting). Triggers and functions are allowlisted in `tests/backend/licensing/integration/SchemaPolicy/` (`SqlLogicPolicyTests`); privileged report queries execute exclusively through `SECURITY DEFINER` entry points.
- **Query semantics**: registered-shop name-prefix `LIKE` queries explicitly escape `\`, `%`, and `_` with a backslash `ESCAPE` clause. Required boolean consent/approval function projections stay non-nullable so an unexpected SQL `NULL` fails materialization rather than silently becoming `false` (while SQL `WHERE` and `CASE` retain three-valued logic).

## Merchant integration

All payloads use `Intelibill.Shared.Contracts.V1` with per-purpose keys (`MerchantBillingDelegation` single-use `jti` recorded in the operation's transaction with `<= 60s` lifetime; `MerchantEvents`; `ShopRegistrations`; `LicensingDelivery` over the shared leased HTTP outbox). Cross-purpose key reuse is rejected, and missing peer origin or signing key disables delivery cleanly.

- **Monotonic enforcement acknowledgement**: `EntitlementSynchronizationReader` tracks `enforcementActivatedAt` monotonically across confirmed `Applied` acknowledgements (never regressing from non-null to null) for `observeOnly` and propagation reporting.
- **Billing change stamps & `LISTEN`/`NOTIFY` pooler constraint**: billing mutations mark the account inside the changing transaction; commit emits a PostgreSQL `NOTIFY` relayed as an identifier-only hint to connected merchant replicas. Because `LISTEN` requires a persistent session connection, change-hint relay does not work through a transaction-mode connection pooler.

## Security invariants

- Isolated database, roles, and signing keys from the merchant API; no public sign-up (bootstrap proof or owner invitation fragment token only; no business session before MFA enrollment).
- Passwords stored as bcrypt hashes; setup, enrollment, invitation, and rotating single-use refresh tokens stored as digests (replaying a consumed refresh token revokes the entire session; refresh never extends absolute session lifetime or MFA freshness).
- Capabilities and sessions revalidate against PostgreSQL on every request and inside write transactions. Catalogue publication confirmation consumes a live 6-digit TOTP code (`IAdminMfaVerifier.ConsumeTotpAsync`) in its **own committed transaction** before the publication commit transaction.
- Default `/api/admin` policy is `ProviderBusinessAccess` (unmarked routes return `403`); state-changing auth routes enforce exact provider origin and CSRF proof; admin and delegated responses set `Cache-Control: no-store`.
- PostgreSQL-backed rate budgets shared across replicas — **never use ASP.NET Core rate-limiting middleware** (its internal timers outlive stopped test/host instances).
- PII-masked `LogEventRedactor` and `SafeSpanProcessor` scrub all logs and spans (`AddLicensingTelemetry` also strips `url.query` and trims outbound `url.full` to scheme/host/port/path before `SafeSpanProcessor`; any future exporter must sit after `SafeSpanProcessor`).
- Shop registration records grant zero billing affiliation, consent, trial, or paid entitlement (`ShopRegistrationsRead` required to view directory).

## Known limitations

- **Refund dispatch worker**: runs only in `Development` and `Testing` against `LocalSimulator` or a Razorpay `Test` pin; in other hosts, approved refunds reserve balance and record access treatment without auto-dispatching to the gateway.
- **Delegation replay table**: nothing purges `merchant_billing_delegation_uses` rows.

## Tests

Commands and startup checks: [README](../README.md#build-run-test). MVC typed body and header binding parity paths remain covered by probe hosts (`415`, 64-level JSON depth, typed headers) even where current controllers read bounded raw bodies directly.
