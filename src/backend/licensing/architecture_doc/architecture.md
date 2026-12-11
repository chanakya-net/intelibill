# Licensing Service Architecture

Scope: `src/backend/licensing/`. Commands and configuration traps: [README](../README.md). Peers: [merchant backend](../../intelibill/architecture_doc/architecture.md), [shared](../../shared/architecture_doc/architecture.md), [admin web](../../../frontend/licensing/architecture_doc/architecture.md), [infrastructure](../../../../.tofu/architecture_doc/architecture.md).

## Boundaries and wire contracts

- Merchant end users never call licensing directly. Shop affiliations and trials start only from signed merchant owner decisions; licensing issues no offline permits (recording only signed merchant device observations).
- Route inventory, bad-input, and wire goldens under `tests/backend/licensing/integration/` pin exact statuses, headers, and bytes and must never be re-recorded to make a breaking change pass.

## Controller, binding, and Wolverine traps

- **Controller rules (`LicensingControllerConventionsTests`)**:
  - Sealed `ControllerBase` classes, never `[ApiController]`, injecting no stores directly (pre-dispatch reads live in `*Gate` types). Route templates omit leading `/` in diagnostics and spans.
  - Every route requires a named policy unless listed in `licensing-route-protocols.tsv`. Actions reading bounded/signed raw bodies bind **zero MVC parameters** (`MerchantDelegationRequest`, `SignedJsonBody`, `PrivateIntegrationRequest`, `GatewayWebhookController`, `BillingContactVerificationController`).
  - **`InvitationRequestGate` 403 ordering exception**: request gates run *before* Wolverine dispatch everywhere **except** invitation management actions, which must dispatch `AuthorizeInvitationManagementQuery` *before* `InvitationRequestGate` so the expected `403` and audit reason win.
  - **Distinct problem families**: never merge `LicensingProblems.Problem` (provider console; request trace ID; unlisted kinds → `400`) with `LicensingProblems.MerchantFailure` / `MerchantProblem` (merchant-facing; `SafeTraceId`; unlisted kinds → `503`).
- **Minimal-API binding parity & no pre-handler FluentValidation**:
  - `MinimalApiBindingParityFilter` enforces Minimal API binding (invariant culture, case-sensitive enums, no form binding or MVC validation, empty `400` / `415`, 64-level JSON depth).
  - Dispatched messages register **zero FluentValidation validators** (`ValidatedMessageTypesTests`): handlers validate input *after* authority checks so unauthorized callers with invalid bodies still receive authority refusals.
- **Wolverine separate message DI scope (`WolverineHandlerGraphTests`)**:
  - Dispatched `record`s override `ToString()` whenever carrying callers, proofs, or payloads; non-dispatched workflows are named `*Operation` without a `Handle` method; `codegen` is the only accepted JasperFx CLI command.
  - Because Wolverine constructs handlers in its own message DI scope rather than the HTTP scope:
    1. **Keyed services are ignored**: inject typed clock wrappers (`ApplicationClock`, `SubscriptionStatusClocks`, `BillingLookupClock`, `TrialDeliveryClock`, `CheckoutClock`), never keyed `TimeProvider`.
    2. **Singletons bake into generated code**: inject scoped wrappers (`ReportingCursors`, `InvoiceIssuanceTargets`, `AdminCredentialSecrets`, `AdminInvitationMail`).
    3. **Concrete public types registered by type are self-constructed**: register concrete collaborators via a factory delegate or behind an Application interface.

## Lock orders, transactions, and persistence traps

- **Lock orders**:
  - Domain writes lock the billing account plus any involved shop's trial or coverage row; never hold a SQL transaction across gateway, merchant API, or SMTP network calls.
  - **Provider authority lock-order exception**: `LockProviderAndAuthorizeAsync` (`CoverageAdminAuthority`, `ReopeningAuthority`, `SuspensionAuthority`, `TrialExtensionAuthority`, `ComplimentaryGrantAuthority`) acquires **provider identity and session locks before any billing-account lock**. Always preserve `provider identity/session → billing account` ordering.
- **Physical-session SMTP lock exception**: persistence uses [shared PostgreSQL persistence](../../shared/architecture_doc/architecture.md#postgresql-persistence) (`RowLockCommandInterceptor.Instance`, transaction-local `LicensingRlsScope`), **except** the account SMTP pin, which holds a **physical-session lock** across its `Sending` commit — a transaction-local lock cannot replace it.
- **Separate-transaction TOTP consumption**: live catalogue publication confirmation consumes the 6-digit TOTP code (`IAdminMfaVerifier.ConsumeTotpAsync`) in its **own committed transaction** before the publication commit transaction.
- **Monotonic enforcement & `LISTEN`/`NOTIFY` pooler constraint**: `EntitlementSynchronizationReader` tracks `enforcementActivatedAt` monotonically across confirmed `Applied` acknowledgements. Billing change-hint relay uses PostgreSQL `LISTEN`/`NOTIFY`, which requires a persistent session connection and breaks through a transaction-mode connection pooler.

## Security and operational limits

- **Rate limiting**: use PostgreSQL-backed rate budgets only — **never ASP.NET Core rate-limiting middleware** (its internal timers outlive stopped test/host instances).
- **Telemetry redaction order**: any future OpenTelemetry exporter must register *after* `SafeSpanProcessor` (`AddLicensingTelemetry` strips `url.query` and trims outbound `url.full` first).
- **Refund dispatch worker**: auto-dispatches only in `Development` and `Testing` (`LocalSimulator` or Razorpay `Test` pin); in other hosts, approved refunds reserve balance and record access treatment without gateway dispatch.
- **Unpurged replay table**: nothing purges `merchant_billing_delegation_uses` rows.
