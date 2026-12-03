# Licensing Service Architecture

Scope: the licensing backend in `src/backend/licensing/` only. Other projects are linked, not described:
[merchant backend](../../intelibill/architecture_doc/architecture.md),
[shared libraries](../../shared/architecture_doc/architecture.md),
[admin web](../../../frontend/licensing/architecture_doc/architecture.md),
[infrastructure](../../../../.tofu/architecture_doc/architecture.md).
Setup, configuration keys and operator procedures are in the [README](../README.md).

## Purpose

The licensing service is a separately deployed ASP.NET Core API with its own PostgreSQL database. It owns:

- provider (InteliBill staff) administrator identities, MFA, sessions, capabilities and audit;
- billing accounts, their members, and the shops affiliated to them;
- the plan catalogue and trial policy (draft, publish, retire);
- subscription terms: trials, complimentary grants, paid periods, capacity changes, cancellation,
  suspension, closure and reopening;
- checkout orders, payments (gateway and manual), refunds and billing documents;
- the entitlement snapshots delivered to the merchant API, and the merchant's signed replies.

It has three callers: the admin web (browser, `/api/admin/**`), the merchant API (service to service,
`/internal/licensing/v1/**`), and payment gateways (`/api/payments/webhooks/{provider}`). Merchant end users
never call it directly.

## Stack

| Concern | Choice |
| --- | --- |
| Runtime | .NET 11 (`net11.0`), ASP.NET Core minimal APIs (no MVC controllers) |
| Persistence | PostgreSQL via Npgsql, EF Core with `EFCore.NamingConventions` (snake_case) |
| Results and validation | `ErrorOr`, `FluentValidation` |
| Logging and tracing | Serilog (compact JSON console behind the shared redactor), OpenTelemetry ASP.NET Core tracing with `SafeSpanProcessor`; no exporter is configured |
| Tokens and keys | `System.IdentityModel.Tokens.Jwt`, ASP.NET Data Protection, `Azure.Identity` + `Azure.Security.KeyVault.Keys` |
| Mail | MailKit (administrator invitations) |
| Packages | Central Package Management from the root `Directory.Packages.props` |

Wolverine is not used here: handlers are plain classes registered in DI and invoked from endpoint delegates.

## Solution Layout

`Intelibill.Licensing.slnx` contains the four projects below, the three shared libraries and
`tests/backend/licensing/integration`. The repository-root `Intelibill.slnx` also includes them.

| Project | References | Responsibility |
| --- | --- | --- |
| `Intelibill.Licensing.Domain` | none | Entities (`Entities/`), pure policies (`Policies/`: billing calendar, proration, grace, renewal, trial extension, checkout and capacity quotes, complimentary access, subscription access), `ValueObjects/SubscriptionAccessFacts` |
| `Intelibill.Licensing.Application` | Domain, `Shared.Contracts` | Handlers, validators, store and gateway ports (`I*Store`, `IPaymentGateway`, `IEntitlementPublisher`), error definitions, one folder per functional area |
| `Intelibill.Licensing.Infrastructure` | Domain, Application, `Shared.Web`, `Shared.Security` | `LicensingDbContext`, migrations, PostgreSQL stores, payment gateway adapters, entitlement transport and delivery, MFA key ring, SMTP mailer, background workers |
| `Intelibill.Licensing.Api` | Application, Infrastructure, `Shared.Web` | `Program.cs`, endpoint mapping, authentication schemes and policies, request gates, the `bootstrap-admin` CLI command, observability setup |

Registration entry points: `AddLicensingApplication` (`Application/DependencyInjection.cs`) and
`AddLicensingInfrastructure` (`Infrastructure/DependencyInjection.cs`), which chains the per-area
`*Registration.cs` files (`BillingDelegationRegistration`, `SubscriptionStatusRegistration`,
`CheckoutRegistration`, `TrialRegistration`, `EntitlementDeliveryRegistration`,
`ComplimentaryGrantRegistration`). API-side handlers and policies are registered in
`Api/AdminIdentities/ProviderSessions.cs` and `Api/Bootstrap/BootstrapAuthorization.cs`.

Api folders mirror the functional areas: `AdminIdentities`, `Audit`, `Billing`, `Bootstrap`, `Catalogue`,
`Coverage`, `Documents`, `Entitlements`, `Grants`, `Payments`, `Refunds`, `Restrictions`, `Status`,
`Subscriptions`, `Trials`, `Observability`.

## Request Flow

`Program.Main` runs either the `bootstrap-admin` CLI command (a plain generic host, no web server) or the
web host. A host failure prints only the exception type and exits 1.

Pipeline order in `Program.BuildApplication`:

1. `ExceptionHandlingMiddleware` (shared safe error envelope), registered first so probes are covered.
2. `/health/live` and `/health/ready` (anonymous, `Cache-Control: no-store`).
3. `UseRouting`, then `AdminRequestBoundary`: for `/api/admin/**` it sets `no-store`, answers 403
   `Admin.AccessDenied` for any endpoint that carries neither authorization metadata nor `AllowAnonymous`,
   and turns database failures into 503 `Bootstrap.StorageUnavailable`.
4. `UseAuthentication`, `UseAuthorization`, then the endpoint groups.

An endpoint delegate reads the authenticated caller, calls an Application handler, and maps `ErrorOr`
errors to `application/problem+json`. Handlers call store ports; Infrastructure stores open the
transaction, set transaction-local `app.*` settings that row-level security policies read, and run SQL.

### Surfaces and authentication

| Surface | Prefix | Authentication |
| --- | --- | --- |
| Provider console | `/api/admin/**` | Scheme `ProviderSession`: an HS256 access JWT (issuer `InteliBill.Licensing.Admin`, carries `sub` and `sid`) in a host-only cookie, re-checked against the persisted session on each request. `BootstrapEnrollment` (enrollment cookie) covers pending MFA enrollment. `ProviderLocalFixture` exists for local invitation fixtures and is refused at startup outside Development/Testing |
| Merchant delegation | `/internal/licensing/v1/customer/**` | Scheme `MerchantBillingDelegation`: an RS256 bearer assertion signed by the merchant API (see Merchant Integration) |
| Merchant events | `/internal/licensing/v1/merchant-events/**` and the other receipt paths in `EntitlementIntegrationEndpoints` | Endpoints are `AllowAnonymous`; each verifies a signed service assertion over path and body before any work |
| Gateway webhooks | `/api/payments/webhooks/{provider}` | `AllowAnonymous`; the provider adapter validates the signature. Body limit 64 KiB (413 above it); a disabled receipt answers 404, a rejected signature 401 |
| Probes | `/health/live`, `/health/ready` | Anonymous |

On Azure Dev, provider requests arrive with the private API `Host` for ingress
routing. The admin request boundary requires that authority and supplies the
configured public HTTPS authority to the existing authentication and CSRF
checks. The original `Origin` header remains the value checked for browser
requests. Both authorities come from API configuration.

Admin authorization policies (`ProviderSessions`) all require the `provider_business_session` claim; some
add a capability claim. The default policy equals `ProviderBusinessAccess`, so a bare `[Authorize]` cannot
be weaker than the business routes. Policy claims are necessary but not sufficient: handlers re-check the
persisted administrator, grant and (where required) recent MFA inside the transaction (`ProviderActor`).

## Functional Areas

### Administrator identity (`AdminIdentities`, `Bootstrap`)

- **First owner**: `bootstrap-admin prepare` (CLI, run with the migrator login) attests a verified email
  and emits a one-time setup proof; `/api/admin/auth/bootstrap` consumes it and creates the owner.
- **Invitations**: a platform owner invites further administrators by email; there is no public sign-up.
- **MFA**: TOTP enrollment with one-use recovery codes. Secrets are protected by the `AdminMfa` key ring
  (`AdminMfaKeys`); an invalid ring fails startup.
- **Sign-in and sessions**: password plus TOTP; `AdminSession` lifetimes are 15 minutes access, 30 minutes
  idle, 12 hours absolute. Refresh credentials rotate per use; reuse revokes the session.
  `/api/admin/sessions` lists and revokes device sessions; `/api/admin/auth/sign-out` ends the current one.
- **Recovery**: anonymous `/api/admin/auth/recovery/{code,reset,continue}` plus a reviewed reset at
  `/api/admin/recovery/resets` behind the `ProviderRecoveryReview` policy
  ([licensing-admin-recovery](../../../../docs/licensing-admin-recovery.md)).
- **Capabilities**: `AdminCapability` flags `Support`, `Billing`, `LicensingManager`,
  `SecurityAdministrator`, `PlatformOwner`, managed through `/api/admin/users`. `PlatformOwner` additionally
  yields the `admin.access.manage`, `admin.invitations.manage`, `admin.audit.identity.read` and
  `admin.recovery.review` claims. Sensitive writes require MFA verified within five minutes.
- **Request gates**: state-changing auth routes require the exact provider origin and a CSRF proof
  (`X-Bootstrap-CSRF` or `X-Admin-CSRF`), plus PostgreSQL-backed rate budgets shared across replicas.

### Audit (`Audit`)

`provider_audit_events` records identity and commercial actions (`AdminAuditActions`,
`AuditEvidenceFactory`). A database trigger (`provider_audit_immutable`) refuses update, delete and
truncate. `GET /api/admin/audit` needs the `admin.audit.identity.read` capability.
`AdminAuditAccessDeniedHandler` records a denial event when a signed-in administrator is forbidden on an
endpoint marked with `AuditDenial` metadata.

### Billing accounts and coverage (`Billing`, `BillingAccounts`, `Coverage`)

Billing accounts with `Owner` and `Manager` members, manager invitations, manager removal and ownership
transfer. Shops are affiliated to an account after the shop owner's decision arrives from the merchant
API. Coverage operations assign unused slots, schedule replacements, request and review replacement
exceptions, and transfer coverage between accounts (customer request, shop consents, provider approval).

Membership, coverage, slot and affiliation rules run in the application writers under the billing-account
lock, plus the shop's coverage lock when a shop is involved. The database backs them only with keys and
constraints (for example at most one active owner per account).

A billing member may share a name on invitation acceptance and update their own display name.
The roster includes an account-local business reference for each active membership. The owner-only
exact-recipient lookup rechecks the live account role and returns an active manager descriptor.
An ownership transfer snapshots the sender's member descriptor at issue when the recipient already
belongs to the account. The proposal label's read policy verifies the recipient's current membership.
Checkout freezes shop labels and references in the order transaction when directory data is available.
Merchant refunds project a stable request reference and the original payment confirmation reference.

### Catalogue (`Catalogue`)

Plans, plan versions and trial policy versions are drafted, published and retired by a Licensing Manager.
Operations are keyed by an operation key and can be re-read (`/api/admin/catalogue/operations/{key}`,
`/catalogue/history`). The merchant side reads the published catalogue through the delegated surface.
`PlanVersion` and `TrialPolicyVersion` own the version lifecycle (Draft, Published, Retired). The publish and
retire handlers write the evidence under catalogue fences; the database only refuses loss of catalogue evidence.

### Trials, grants and status (`Trials`, `Grants`, `Status`)

- Shop trials start from the merchant side (owner consent delivery); provider trial extensions go through
  `/api/admin/accounts/{account}/…` with preview and operation-key recovery.
- Complimentary grants are provider-issued access (preview, create, recover by operation key).
- Trial, extension and grant eligibility is checked in the handlers under the billing-account lock, with the
  shop's trial or coverage lock where a shop is named.
- Status: `SubscriptionAccessPolicy` projects `SubscriptionAccessFacts` (basis `Paid`, `Trial`,
  `Complimentary`, `Temporary`, `Transition`) to a `SubscriptionAccessState` (`PendingActivation`,
  `Scheduled`, `Active`, `Grace`, `Expired`, `Suspended`, `EvidenceIncomplete`, `NeedsReview`). Status
  evaluation reads a keyed clock (`subscription-status`) once per response; only test hosts replace it.

### Subscriptions and restrictions (`Subscriptions`, `Changes`, `Restrictions`)

Capacity change quotes and paid capacity increases, scheduled capacity reductions, scheduled cancellation
and its withdrawal, provider suspensions and releases, shop and account closure proposals with owner
consent, and reviewed reopening.

Suspension, release, reopening, capacity change and cancellation rules run in their handlers and stores under
the billing-account lock. `ScheduledReductionLifecycle` owns the scheduled reduction states, and
`CapacityChangeQuoteEvidence`, `CapacityReductionEvidence` and `SubscriptionCancellationEvidence` check each
change against the source it was quoted from. Unique keys and deferrable foreign keys back the sequencing.

### Payments, refunds and documents (`Payments`, `Refunds`, `Documents`)

- **Checkout**: quote-based orders (`CheckoutQuotePolicy`, 15-minute quote lifetime), acceptance, then a
  payment attempt pinned to one provider configuration. `CheckoutOrderStore` writes an order from one quote
  and its source, checked by `CheckoutOrderEvidence`, under the billing-account lock.
- **Gateways**: `IPaymentGateway` is the provider-neutral port. Adapters: `RazorpayGateway`
  (`Payments/Razorpay`) and `DevelopmentPaymentGateway` (`Payments/Development`, Development/Testing
  only). No SQL transaction is held across a gateway call.
- **Reconciliation**: webhooks are stored in a gateway inbox and processed by `GatewayInboxWorker`;
  `PendingPaymentAttemptWorker` claims due attempts under leases and reads the provider;
  `RefundAttemptWorker` pumps refund attempts. All three are hosted services on a 2-second timer and do
  nothing when `Payments:ReconcileInBackground=false`; `RefundAttemptWorker` additionally runs only in
  Development/Testing.
- **Manual payments**: provider-confirmed receipts with protected evidence; unmatched payments go to a
  review queue; immutable payment confirmations are readable by both sides.
- **Evidence and fulfilment**: handlers and stores build attempts, captures, confirmations and fulfilment from
  their source rows under the billing-account lock. `PaymentFulfilmentPolicy`, `PaymentFulfilmentCompletenessPolicy`
  and `PaidShopCoveragePolicy` decide what a payment funds and which shops it covers; a new attempt is queued for
  `PendingPaymentAttemptWorker` in the transaction that creates it.
- **Refunds**: customer refund requests and provider approval, sent once through the pinned gateway.
  `ApproveRefundHandler` approves under the billing-account and receipt locks, and `RefundApprovalStore` writes
  the approval and its settlement work in one transaction.
- **Billing documents**: PDF upload, validation (`Application/Documents/Pdf*.cs`), supersession and
  download. A superseding version names its immediate predecessor.

### Offline device observations (`Entitlements`, `Coverage/DevicePermitStatus.cs`)

Licensing does not issue offline permits. It receives signed `OfflineDeviceObservationV1` events from the
merchant API, stores them in `offline_device_observations`, and exposes a provider read of device contact
and outstanding permits (`GET /api/admin/accounts/{account}/device-permits`). Coverage replacement and
transfer logic also reads these observations.

### Licence notices and email delivery (`Notifications`)

- **Planning**: `NotificationPlanningWorker` (configured under `Notifications:*`) schedules immutable
  reminder intents into `notification_jobs` and `notification_channel_additions` (forced RLS) for trial,
  paid and grace thresholds. Recipient identities and `(shop, account, affiliation)` proofs are fetched
  outside SQL transactions via signed RS256 requests to merchant's
  `POST /internal/merchant/v1/licensing/notice-recipients`, then re-checked under the account lock.
  Every pass re-plans each account that still has a future threshold, and each lookup costs one Key Vault
  signature on each side, so `Notifications:IntervalMilliseconds` (default 5000, at most 300000) sets the
  signing rate. Thresholds are planned days ahead; a threshold that becomes due less than one interval
  after the change that created it is not planned. Dev runs at 60000.
- **Change-driven planning** (`Notifications:ChangeDriven`, on by default): a pass plans only the
  accounts that are due in `notification_planning_schedule`, so a quiet account costs no merchant lookup.
  `BillingChangeVersions.AccountAsync` marks every changed account `change_pending` in the committing transaction,
  while entitlement snapshot acknowledgements use `AccountWithoutPlanningAsync` so delivery-status updates bump
  billing UI stamps without re-triggering reminder planning.
  `ScheduledNotificationPlanning` plans each due account and reschedules it `PreDueMinutes` (10) before its next
  reminder, when the merchant-owned recipients are read again; the row is removed when no reminder remains. The
  row's `revision` advances on every change, so a change committed while the account is being planned keeps it
  due. The first pass after a start and then every `SweepIntervalMinutes` (60 by default, 720 in Dev) mark every account with a live
  term, which backfills accounts planned before the schedule existed and covers a threshold that appears only
  with the passage of time. Turning the switch off restores the full pass; the schedule rows stay.
- **Reads**: separate contracts serve operational shop guidance (`GET /api/licensing/shops/{shopId}/notices`),
  commercial account notices and paged billing contacts (`GET /api/billing/accounts/{accountId}/notices`,
  `notice-contacts`), and live capability-filtered provider previews
  (`GET /api/admin/accounts/{accountId}/notifications`, `no-store`, Support redacted).
- **Email delivery**: the outbox worker (`BillingEmail:*`, local Mailpit capture only in Development/Testing
  without credentials) claims due jobs with `SKIP LOCKED`, re-verifies recipient authority, scope and
  threshold under the shared account advisory lock before SMTP handoff, suppresses obsolete reminders with
  recorded reason codes, and records `SmtpAccepted` or `Uncertain` (no automatic retry on `Uncertain`).
  The shared lock is a session lock pinned from the `Sending` commit until the SMTP reply, so account writers
  wait for the handoff. Releasing it never fails the delivery: the SMTP reply is still recorded. If the pinned
  session dies mid-handoff its lock goes with it, and writers can proceed before the reply.
  Queued mailbox proofs are Data-Protection-encrypted and require a shared licensing key ring across replicas.
- **Proof confirmation page**: anonymous `POST /billing-contact/verify` spends one fixed window of 60
  confirmations a minute in `bootstrap_rate_buckets` (bucket 6, `PostgresContactProofBudget`), shared by every
  replica, before any other check; a spent window answers an empty `429` with `Retry-After`. The service uses
  no ASP.NET Core rate-limiting middleware, whose limiters run timers that outlive a stopped host.
- **Delivery leases**: `NotificationEmailDeliveryPolicy` (Domain) owns the lease and delivery state machine
  (60-second leases, bounded retries with backoff). `NotificationEmailDeliveryStore` claims due deliveries one
  account at a time with `FOR UPDATE SKIP LOCKED` and records each change with its history event in one
  transaction.

### Provider reporting and attention queues (`Reporting`)

All provider reporting endpoints are read-only, `no-store`, run inside repeatable-read transactions
(`InReportingTransactionAsync`), authorize live identity/session capabilities before validating filters or
cursors (`ReportingReadScope`), and page with Data-Protection-signed cursors fenced against live drift
(`409 Reporting.Restart`). Read-only provider scopes lock the live identity and session `FOR SHARE` in
that order until the read finishes. Concurrent reads can proceed while grant updates and session revocation
still wait for the read to release its locks. Request authentication advances the idle timestamp when
needed and verifies current authority under a shared session lock when the timestamp has already been recorded.

- **Access overview and timeline** (`GET /api/admin/accounts/{account}/access-overview`, `timeline`):
  licensing-only read of current agreement basis, next agreement change, restrictions, closures, propagation
  receipts, device permits and immutable decision history, filtered by live grant before ordering and paging.
- **Money report** (`GET /api/admin/reports/money`): Billing-only verified receipts, confirmed/pending
  refunds, net confirmations, unpaid orders and conditional forecast (`IfOpenOrdersPaidInFull`); bank
  settlement is always reported unavailable. Reads execute solely through `SECURITY DEFINER`
  `public.billing_money_facts(...)`.
- **Finance and access attention queues** (`GET /api/admin/attention/finance`, `access`): role-filtered
  queues for unresolved finance items (including missing accounting invoices under optional
  `Reporting:InvoiceIssuanceTarget`) and access/delivery items (ending exceptions, pending capacity, stale
  acknowledgements, delivery dead letters, reviewed recoveries), returning typed action references mapped to
  existing workflows. Reads execute solely through `SECURITY DEFINER` `public.finance_attention_facts(...)`
  and `public.access_attention_facts(...)`; only the entry points receive runtime `EXECUTE`.

## Payment Provider Resolution

The licensing resolver's synchronous `ForPin` port calls `PaymentProviderBindings.Find` for
immutable credential-reference metadata. Its first lookup per pin per dependency-injection
scope performs a synchronous PostgreSQL `SingleOrDefault()` and blocks the calling thread,
including request and worker threads. A scoped cache includes missing results, so repeated
lookups of that pin in the same scope do not repeat the read; retained profile configuration
is bounded to 32 entries. Binding writes remain asynchronous in the authorized transaction.

Follow-up: when retiring the legacy synchronous `ForNewAttempts` bootstrap seam, make the
resolver and binding reads asynchronous end to end, preserving exact historical pins and
fail-closed routing. This slice retains the existing port and adds no refund workflow.

Supporting facts from `PaymentGatewayResolver`, `PaymentProviderConfiguration` and `PaymentProviderBindings`:

- A `PaymentProviderPin` is (provider id, account id, environment, configuration version). An attempt is
  served only by the adapter matching its exact pin.
- Profiles come from `Payments:Profiles` and hold references to credential configuration, never secret
  values. `payment_provider_bindings` stores pin, profile id and references; a profile whose references
  differ from the stored binding fails with `ConfigurationReused`.
- `ForNewAttempts` selects Razorpay when `Payments:Mode=Razorpay`, the simulator when
  `Payments:Mode=LocalSimulator` in Development/Testing, otherwise none.
- The simulator is refused outside Development/Testing on every path.
- `/api/admin/payment-providers` lists profile status and records the provider selection for new attempts.

## Persistence

- **Context**: `LicensingDbContext` (`Infrastructure/Data`) uses snake_case
  naming. The API owns one pooled data source configured by `LicensingDatabase`.
  The EF migration bundle and owner bootstrap CLI use `LicensingMigrationDatabase`
  and own their data source for the context lifetime. Both use the same data source
  factory for password and Entra authentication. In Entra mode, the Azure SDK
  caches and refreshes PostgreSQL access tokens, and connections verify TLS.
- **Mappings**: `IEntityTypeConfiguration<T>` classes in `Data/Configurations` and beside their stores
  (`*Mapping(s).cs`). The EF model covers identity, audit, billing accounts and catalogue tables. Most
  other stores use interpolated SQL through `db.Database` against tables and SQL functions that exist only
  in the migration SQL.
- **Migrations**: one migration, `20261129150002_Baseline`, runs the embedded `pg_dump` script
  `Migrations/20261129150002_Baseline.sql` (tables, functions, triggers, row-level security policies,
  privileges, seed rows). Never edit the script; add new migrations after it. `Down` throws: recreate the
  database instead of reverting.
- **The API never migrates.** `LicensingDbContextFactory` (design time, bundle and the `bootstrap-admin`
  CLI) reads `LicensingMigrationDatabase__*` from environment variables. `Dockerfile.migrate` builds a
  self-contained EF migration bundle image. The tooling context gives each command five minutes to
  accommodate the single-command baseline and longer migrations. The runtime API keeps its configured
  command timeout. The Dev job also reconciles and verifies runtime grants
  under the migrator's identity. It checks read-only migration history and denial of access to the
  private finance sequence and Merchant database.
- **Roles**: the migrator login owns the database and schema; the API uses a separate restricted runtime
  login. `/health/ready` runs `LicensingRuntimeRolePolicy.Query` and reports ready only when the session
  role is not superuser, has no `BYPASSRLS`, `CREATEDB`, `CREATEROLE` or `REPLICATION`, holds no predefined
  `pg_*` role, does not own the database or objects in it, has no `CREATE` on the database or any schema,
  cannot create temporary tables, and has no admin option on any role. Local role setup is `scripts/db/local-licensing-role.sql`.
- **Row-level security**: policies read transaction-local settings such as `app.billing_account_id`,
  `app.billing_actor_id` and `app.entitlement_account_id`, set by the stores with `set_config(…, true)` so
  commit or rollback clears them before the pooled connection is reused.
- **Database logic**: business rules, state transitions, locks and writes belong in Domain and
  Application, not in SQL (`.agents/rules/maintainability.md` §4). A trigger may only refuse UPDATE,
  DELETE or TRUNCATE of recorded evidence; a new SQL function may only read (a `SECURITY DEFINER`
  report or planner entry point that checks its caller, or an RLS helper). `SqlLogicPolicyTests`
  compares every trigger function and SQL function in a migrated database with
  `tests/backend/licensing/integration/SchemaPolicy/*.txt`, so a new one fails the build until it is
  listed deliberately.
- **Lock timeouts**: `AddDatabaseLockTimeouts` from `Shared.Web` (section `DatabaseLocks`).
- **Outbox**: outbound merchant deliveries use the shared leased HTTP outbox (`LeasedHttpOutbox`,
  `LeasedHttpDeliveryWorker`) on the licensing database.

## Merchant Integration

All contracts (paths, limits, DTOs, JSON options) are the `V1` types in `Intelibill.Shared.Contracts`.
The two services share no database. Three signed channels exist:

| Direction | Mechanism | Licensing side |
| --- | --- | --- |
| Merchant to licensing, on behalf of a user | Billing delegation assertion (`MerchantBillingDelegationV1`): RS256 JWT, issuer `InteliBill.Merchant.Billing`, audience `InteliBill.Licensing.Customer`, lifetime at most 60 seconds | `MerchantBillingDelegationVerifier` checks exact header and payload fields against `MerchantBillingVerification:PublicKeys`. The endpoint requires the assertion's action, method, path, `X-Billing-Request-Id` and body SHA-256 to match the request. `PostgresBillingDelegationAccess` then authorizes membership and records the `jti` in `merchant_billing_delegation_uses` inside the operation's transaction, so an assertion is used once |
| Merchant to licensing, service events | `SignedServiceAssertion.MerchantEvents` (RS256, 60 seconds) over path and body | `EntitlementIntegrationEndpoints` + `EntitlementMerchantEvents`: snapshot acknowledgement and reconciliation, capacity and reduction receipts, coverage slot, replacement, exception and transfer consents and receipts, offline device observations |
| Licensing to merchant | `SignedServiceAssertion.LicensingDelivery`, signed with an Azure Key Vault key through managed identity, or a local key in Development/Testing. `LicensingVaultSigningKeys` (singleton) keeps one vault client for the pinned key version, so a signature is one vault call; it reads the key again every 6 hours to recheck that it is enabled, 2048 to 4096 bits and distinct from the other purposes' keys (every 30 seconds while refused) | `EntitlementPublisher` writes snapshots and commands to the outbox; `LicensingEntitlementDelivery` posts them to the configured merchant origin (section `EntitlementDelivery`) and validates the acknowledgement digest. `QueueDueAsync` also publishes entitlements due for re-verification and due capacity reductions |

Additional points:

- Shop affiliation decisions and shop trial consents arrive on their own delivery paths with separate key
  sections (`ShopAffiliationDelivery`, `ShopTrialDelivery`). `LicensingEntitlementTransport` requires the
  entitlement keys to be distinct from the keys of the other purposes.
- Synchronous outbound checks (for example `MerchantCoverageTransferAuthorityClient` and
  `/internal/merchant/v1/licensing/notice-recipients`) use a signed request and a signed reply with a short
  timeout, hold no SQL transaction across the call, and treat any fault as unavailable.
- When no merchant origin or signing key is configured, delivery is disabled rather than attempted.

Merchant-side enforcement of entitlements is described in the
[merchant backend doc](../../intelibill/architecture_doc/architecture.md).

## Shared Libraries

Details: [shared libraries doc](../../shared/architecture_doc/architecture.md).

| Library | Used here for |
| --- | --- |
| `Intelibill.Shared.Contracts` | `V1` wire contracts with the merchant API, `OpaqueTokenV1` |
| `Intelibill.Shared.Security` | `BcryptPasswordHashing`, `OpaqueTokenPrimitives`, `SignedServiceAssertion`, `EntitlementTransportOptions` |
| `Intelibill.Shared.Web` | `ExceptionHandlingMiddleware`, `AddSafeErrorHandling`, `LogEventRedactor` and redacted sinks, `SafeDiagnosticWriter`, `SafeSpanProcessor`, `PrivateIntegrationRequest`, leased HTTP outbox and worker, database lock timeouts |

## Security Invariants

- Separate database, logins and signing keys from the merchant API; the runtime login holds no schema or
  role authority and readiness enforces it.
- No public sign-up. Administrators exist only through the bootstrap proof or an owner invitation, and
  hold no business session until MFA enrollment completes.
- Credentials at rest: passwords as bcrypt hashes; setup proofs, enrollment, invitation and refresh
  credentials as digests.
- Session and capability claims are re-validated against PostgreSQL on every request and again inside
  write transactions.
- Every `/api/admin` endpoint must declare authorization or `AllowAnonymous`; otherwise the boundary
  answers 403. Admin and delegated responses are `no-store`.
- Service-to-service requests are bound to path and body digest, short-lived, and single-use where they
  authorize a user action. Verification failures answer 401.
- Payment secrets never enter the database or the routing API; only configuration references do. The
  payment simulator, local mail capture, admin fixtures and loopback HTTP are limited to Development and
  Testing.
- Dependency failures fail closed: storage faults answer 503, missing keys disable the affected feature
  (sign-in without `AdminSessions:SigningKey`, MFA without its key ring, delivery without a signing route).
- Logs pass through the shared redactor with PII masking on by default; spans drop exception text. Do not
  log exception messages, tokens, links or DTOs by hand.
- `provider_audit_events` is append-only at the database level.

## Tests

| Location | Content |
| --- | --- |
| `tests/backend/licensing/integration/` | xUnit project `Intelibill.Licensing.Integration.Tests`. Classes are named for the behaviour they verify (`OwnerBootstrapTests`, `ComplimentaryGrantTests`, …) and split into partials by concern. It references both the licensing and merchant APIs and runs real hosts (`LicensingApiFactory`, `MerchantStartupProbeFactory`) against Testcontainers PostgreSQL (`LicensingPostgreSqlFixture`), with `MailpitFixture` and `FakeRazorpay` as stand-ins. `*BrowserTests.cs` classes launch the Playwright specs with `bun x playwright test` |
| `tests/backend/licensing/browser/` | Playwright specs and configs named for the behaviour they cover (`<behaviour>.spec.ts`, `playwright.<behaviour>.config.ts`) |
| `tests/backend/licensing/acceptance/` | Acceptance criteria per slice (`*.md`), `run-<behaviour>-browser.sh` runners, `p01-foundation-harness.test.sh` |
| `tests/contracts/licensing/` | Versioned JSON contract fixtures shared with the merchant side (`*-v1.json`) and scenario notes |

Shop trials with live entitlement delivery own their catalogue, licensing and merchant hosts. Fixture teardown
awaits all three hosts before dropping the trial database, so an in-flight delivery poll can finish.

The P04 enforcement inventory lives with its consumer in the merchant integration suite.
See [P04 online enforcement acceptance](../../../../tests/backend/licensing/acceptance/p04-enforcement.md).

Run with `scripts/dev/test-integration.sh --licensing [-- --filter-class "*..."]` from the repository root (Docker
required). Run targeted filters for the touched area first; run the whole suite only when shared database,
entitlement or delegation seams change. Parallelism and test-host differences are in
[licensing-rollout](../../../../docs/licensing-rollout.md#backend-integration-tests).

## Related Notes

| Document | Topic |
| --- | --- |
| [licensing-rollout](../../../../docs/licensing-rollout.md) | Local stack, ports, databases and identities, configuration keys, CI, per-slice rollout notes |
| [licensing-admin-recovery](../../../../docs/licensing-admin-recovery.md) | Administrator recovery |
| [licensing-shop-affiliation](../../../../docs/licensing-shop-affiliation.md) | Shop affiliation |
| [licensing-access-status](../../../../docs/licensing-access-status.md) | Access status and deadlines |
| [licensing-shop-trial](../../../../docs/licensing-shop-trial.md) | Shop trials |
| [licensing-trial-extension](../../../../docs/licensing-trial-extension.md) | Trial extensions |
| [licensing-complimentary-grant](../../../../docs/licensing-complimentary-grant.md) | Complimentary grants |
| [licensing-entitlement-delivery](../../../../docs/licensing-entitlement-delivery.md) | Entitlement delivery |
| [licensing-synchronization-status](../../../../docs/licensing-synchronization-status.md) | Synchronization status |
| [licensing-scheduled-cancellation](../../../../docs/licensing-scheduled-cancellation.md) | Scheduled cancellation |
| [licensing-cancellation-withdrawal](../../../../docs/licensing-cancellation-withdrawal.md) | Cancellation withdrawal |

## Shop registration directory

The private registered-shop receiver verifies the merchant registration purpose, canonical path and exact request digest. A transaction serializes each event, shop and reference, retains the receipt, and applies the newest full snapshot. Event or revision conflicts are quarantined. Registration readers require an explicit grant and a live provider session at lookup time. Other workflows can read labels only for their own eligible shops. Discovery creates no affiliation, consent, trial or paid access.

When a newer shop snapshot changes the projection, the receiver advances the single-row `shop_directory_cursor` in that transaction. Its row lock orders committed revisions across writers. A duplicate, stale or quarantined snapshot leaves the cursor unchanged. Each subscribed provider WebSocket samples this cursor under the same live authority checks as a directory lookup every two seconds. The hub emits an empty change hint on connection and when the committed revision changes.

## Billing discovery and owner consent

Account and order creation allocate stable references under database uniqueness constraints and retry a collision behind a savepoint. Provider lookups check live capabilities and workflow eligibility before matching names, references or canonical IDs. A batch descriptor read resolves at most 100 account/order pairs under the same scope. Lookup continuations bind the actor, session, purpose, parent account and filters. Verified payments and manual receipts freeze their PAY or MAN reference alongside the ACC, ORD and RCT references at issuance.

Reopening consent records the signed merchant actor, membership ID and authority version for one closure target. Provider confirmation sends a signed challenge to the merchant to recheck the verified active owner and affiliation under the merchant authority locks. A replacement owner or a newer authority version requires fresh consent. An already committed operation recovers its original decision after the provider session and MFA checks.

## Durable billing change stamps

Each committed billing change marks its account. The EF transaction interceptor coalesces marks per account and flushes the counters after all workflow locks and before commit. A rollback includes the counters. The global finance revision serializes committed changes across accounts. Each account has separate ordinary and owner-only stamps. Capacity reductions affect the current owner stamp. Capacity increases affect a separate stamp visible only to the creating actor while that actor is the current Billing Owner. A committed entitlement change is visible to the account. Catalogue publication and withdrawal update only the active public offer partition for their source. Drafts and private custom terms have no public stamp.

The two observation actions accept a five-second signed GET bound to its exact action, path, request and empty-body digest. Licensing opens a PostgreSQL read-only transaction and checks the current billing membership on every account observation. An actor-only request reads the active catalogue partition. These actions cannot enter generic billing mutation or replay-consumption paths. Reuse during the five-second window permits only another live-authorized opaque stamp read. Ordinary billing delegations retain their single-use replay ledger and expiry checks. Each stamp is durable and indexed, so a reconnect can catch up from another service instance. The actor-only stream also carries a membership stamp for the current merchant’s account choices and inbox. Account-scoped streams omit that stamp.

The provider finance hub accepts the configured same-origin WebSocket with a live Billing grant. Its database reader checks the operator and session in the reporting transaction before returning a revision. The hub sends an initial hint and a further hint when that revision advances. If authorization ends, the client drops protected finance results. Provider clients share one connection per tab while a finance view is active.

**Billing change hints for the merchant.** The interceptor's flush also calls `pg_notify` on
`billing_change_hints` with the changed accounts, actors and catalogue flag, inside the changing transaction, so
PostgreSQL delivers it only on commit and to every Licensing replica. `BillingChangeHintRelay` listens on that
channel and hands each notification to `IBillingChangeHintPublisher`; `BillingChangeHintsHub`
(`/internal/licensing/v1/billing-change-hints`) sends it as `BillingChangeHintV1` to the merchant replicas connected
to this replica. A commit on any replica therefore reaches every connected merchant. The relay holds its
connection only while a merchant is connected, takes it from `LicensingDbContext`, and after every (re)connect
sends an `Everything` hint because changes committed meanwhile were not heard; a change too wide for the 8000-byte
payload is announced the same way. A merchant connection is admitted in `OnConnectedAsync` by a
`SignedServiceAssertion.MerchantEvents` assertion over that path and an empty body; a failed or replayed assertion
is closed before it joins the group. A hint carries identifiers only and grants nothing: the merchant answers with
the signed observation above, which rechecks the live membership and audience. LISTEN needs a session connection,
so it does not work through a transaction-mode connection pooler.
