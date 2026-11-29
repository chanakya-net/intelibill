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
| Runtime | .NET 10 (`net10.0`), ASP.NET Core minimal APIs (no MVC controllers) |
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
  ([licensing-admin-recovery](../../../../docs/licensing-admin-recovery.md)). Once an administrator has a
  recovery record, only recovery issues their enrollment credential: bootstrap resume refuses them under
  the administrator row lock (`BootstrapStore.LockPendingOwnerAsync`).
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

Membership rules run in C# under the billing-account lock (`BillingAccountLock`): an account is created
with its only owner in one transaction (`BillingAccount.Create`, `BillingAccountStore`), removal refuses
the owner, and ownership transfer commits only when the owner change succeeds; the unique index
`ux_billing_account_members_active_owner` keeps at most one active owner. Invitation acceptance moves the
invitation from revision 1 to 2 and writes the manager row it names from the same values. Every entitlement
head writer advances `revision = revision + 1` in one statement.

Coverage, slot and affiliation rules live in the writers, not in triggers. Affiliation delivery
(`ShopAffiliationStore.ApplyAsync`) takes the billing-account lock, then requires the recorded request inside its
window, its refund boundary and, for a term, one that is current, has a free slot, is not under a scheduled
cancellation and was not created by a payment, a trial or a complimentary grant (those belong to the shops they
name; the request answers `Billing.AffiliationConflict` for them); a refused selection is stored as **Needs review**.
A slot request takes the account lock and then the shop's coverage lock (`'g' || shop_id`) before judging the paid
term, cancellation revision and shop eligibility; the owner's consent repeats those checks and the free-slot check
under the same locks before it applies. The exception, approval, replacement and transfer proposal writers name the
state each update leaves and write each consent, revoke, consume and abort event once, while it is still null.

### Catalogue (`Catalogue`)

Plans, plan versions and trial policy versions are drafted, published and retired by a Licensing Manager.
Operations are keyed by an operation key and can be re-read (`/api/admin/catalogue/operations/{key}`,
`/catalogue/history`). The merchant side reads the published catalogue through the delegated surface.
`PlanVersion` and `TrialPolicyVersion` own the lifecycle (Draft to Published to Retired, one revision per
change, never dated earlier than the last), build a successor from its published source, and build the
publication and retirement evidence from the version itself. The publish and retire handlers write a
public plan's offer and its withdrawal, and retire a predecessor only for the successor they publish, all
under the catalogue fences (`catalogue:plan:{id}`, `catalogue:trial`, `catalogue:operation:…`). The
database keeps only `refuse_catalogue_evidence_loss`, which refuses deleting versions and changing or
deleting plans, draft changes, preparations, publications, offers, retirements and withdrawals.

### Trials, grants and status (`Trials`, `Grants`, `Status`)

- Shop trials start from the merchant side (owner consent delivery); provider trial extensions go through
  `/api/admin/accounts/{account}/…` with preview and operation-key recovery.
- Complimentary grants are provider-issued access (preview, create, recover by operation key).
- Trial and grant rules live in the handlers, not in triggers, after the billing-account lock
  (`'b' || account_id`). `StartTrialHandler` refuses a shop that appears in any paid fulfilment
  (`CoverageExists`). `ExtendTrialHandler` also takes the shop's trial lock (`'t' || shop_id`, shared with trial
  delivery) and extends only the account's own unconverted trial of a shop affiliated outside a paid term, from
  its current end at the next version (`TrialExtension.NotEligible` once a fulfilment converted it). Both grant
  writers (`GrantComplimentaryAccessHandler` and the courtesy-bridge consume receipt) take each named shop's
  coverage lock (`'g' || shop_id`, shop order) and apply `ComplimentaryGrantShopPolicy`: still affiliated through
  the frozen request, no overlapping complimentary window, no other in-flight courtesy bridge (`Grant.Overlap`).
  Deferrable foreign keys require each extension's and grant's receipt, and a receipt naming a payment order its
  service restoration adjustment, by commit.
- Status: `SubscriptionAccessPolicy` projects `SubscriptionAccessFacts` (basis `Paid`, `Trial`,
  `Complimentary`, `Temporary`, `Transition`) to a `SubscriptionAccessState` (`PendingActivation`,
  `Scheduled`, `Active`, `Grace`, `Expired`, `Suspended`, `EvidenceIncomplete`, `NeedsReview`). Status
  evaluation reads a keyed clock (`subscription-status`) once per response; only test hosts replace it.

### Subscriptions and restrictions (`Subscriptions`, `Changes`, `Restrictions`)

Capacity change quotes and paid capacity increases, scheduled capacity reductions, scheduled cancellation
and its withdrawal, provider suspensions and releases, shop and account closure proposals with owner
consent, and reviewed reopening.

Suspension, release and reopening sequencing lives in the handlers, not in triggers, and runs after they
take the billing-account lock (`'b' || account_id`). `SuspendAccessHandler` saves the next version of a
scope only when the operator previewed that version and the scope has no active suspension;
`ReleaseSuspensionHandler` releases an unreleased suspension at its next version, no earlier than it was
recorded; `ReviewReopeningHandler` reopens an active closure target of the current affiliation at the next
shop closure version, with owner consent given after the closure. The stores write each prior revision from
the current entitlement head, and a reopening's `opens_shop` from the shop's other active closures, in the
insert. Losers answer `Suspension.VersionConflict` or `Reopening.AlreadyReopened`; unique keys on scope
version, released restriction and reopened closure target back this up.

Capacity change and cancellation rules also live in the writers, not in triggers, under the same lock. A
quote, reduction preview or schedule is checked against the source its header, snapshot and shop rows are
written from (`CapacityChangeQuoteEvidence`, `CapacityReductionEvidence`: shop count and hash, current
capacity and paid interval, unsuperseded term; a schedule also carries its unexpired preview and retains
shops whose live members fit the target allowance). Each shop is written only while still affiliated under
the request and name the source read; a refusal answers the quote's or reduction's `SourceChanged` code and
commits nothing. Shop rows must name their header's replay id at commit (deferrable foreign keys
`capacity_change_quote_shops_quote_replay_fkey`, `capacity_reduction_preview_shops_preview_replay_fkey`,
`scheduled_capacity_reduction_shops_schedule_replay_fkey`). `ScheduledReductionLifecycle` owns the
forward-only reduction states; every update names its move and is guarded (order and payment set once,
rising resolution generation, `Applied` only with its consume command and successor term). A capacity
increase is funded from its payable quote at the order's amount and decided only while `Pending`.
Cancellations need an unrenewed priced paid term ending at the change (`SubscriptionCancellationEvidence`);
shops are frozen only from the current cancellation scope, a withdrawal copies the scheduled change it
directly follows, and the receipt names a live Owner or Manager. Refusals answer
`Billing.CancellationConflict`.

### Payments, refunds and documents (`Payments`, `Refunds`, `Documents`)

- **Checkout**: quote-based orders (`CheckoutQuotePolicy`, 15-minute quote lifetime), acceptance, then a
  payment attempt pinned to one provider configuration. The order rules live in the writers, not in
  triggers, under the billing-account lock. A first purchase, renewal, capacity increase or reduction order is
  written by `CheckoutOrderStore.SaveAsync` from one quote and its source: `CheckoutOrderEvidence` checks that
  the shop count and hash name exactly the written shops, the package is final INR, a renewal or increase
  covers the term's whole effective roster and the fresh-start summary matches the frozen trial sources; each
  shop is written only while still affiliated under the request the quote read, and each trial source only
  while it is the shop's latest revision. A refusal answers `Billing.CheckoutSourceChanged` and commits
  nothing. Shop rows must name their header's replay id at commit (deferrable foreign key
  `checkout_order_shops_order_replay_fkey`). An acceptance is written from the live Owner or Manager row,
  the consumed delegation and the retained quote inside its window.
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
- **Evidence rules** live in the handlers and stores, not in triggers. `StartCheckoutPaymentHandler` builds
  an attempt only from its accepted, unexpired order and the current provider selection, and
  `PaymentStore.InsertAttemptAsync` queues it for `PendingPaymentAttemptWorker` in the same transaction
  (`attempt_queue` policy). A capture funds only its attempt's pin, amount, currency and recorded provider
  order (`PaymentFulfilmentPolicy.Funds`). Confirmations, manual receipts and review cases are written from
  their source rows in one statement; a reviewed recovery fulfils the case's own receipt; a provider
  selection advances the routing revision by exactly one after its audit row. A manual receipt that names a
  term must be fulfilled for that term in the same transaction (deferrable foreign key
  `manual_receipt_term_fulfilled`).
- **Fulfilment rules** live in the writers, not in triggers, all under the billing-account lock. Each paid
  shop link is written by `PaidShopLinks`, which takes the shop's coverage lock (`'g' || shop_id`, shop
  order), computes the coverage the link carries (a renewal keeps the prior link, else the slot handoff on
  the prior roster, else the replacement it applied; a slot consent starts at the applied assignment) and
  refuses a shop that `PaidShopCoveragePolicy` rules out or another paid coverage overlaps.
  `PaymentFulfilmentCompletenessPolicy` checks the written fulfilment (price, capacity, shop counts, payment
  evidence, fresh start, quoted predecessor, continuity, carried or reduced capacity) before anything is
  published; `PaymentStore.FulfilAsync` answers `Payment.FulfilmentCoverageInvalid`,
  `Payment.FulfilmentTrialChanged` or `Payment.FulfilmentEvidenceIncomplete` and commits nothing. Converted
  trials must still match the accepted trial evidence (`PaymentTrialConversionPolicy`); fresh starts and
  restoration holds copy the account head read under lock. A slot handoff takes both shops' coverage locks
  and is admitted by `PaidSlotHandoffPolicy`.
- **Refunds**: customer refund requests and provider approval, sent once through the pinned gateway. The
  rules live in the handlers and stores, not in triggers. `CreateRefundRequestHandler` builds a request only
  from the verified payment confirmation it names. `ApproveRefundHandler` holds the billing account fence and
  then the original payment's receipt lock (`lock_refund_receipt`), checks recent MFA, and takes the next
  receipt revision, the remaining refundable amount and the funded term's next revision, dates and shops from
  reads made under those locks. `RefundApprovalStore.SaveAsync` writes the approval, its access decision and,
  in the same transaction, the settlement work: an applied `refund_applications` row for a manual payment, or
  a `refund_attempts` row and a `Reserved` `refund_work` row for an online one (insert policies
  `manual_decision_application`, `approval_attempt`, `attempt_work`). An approval must have its decision at
  commit (deferrable foreign key `refund_approval_decided`).
- **Billing documents**: PDF upload, validation (`Application/Documents/Pdf*.cs`), supersession and
  download. A superseding version names a predecessor of the same account, order, document and kind, one
  version lower (foreign key `billing_document_predecessor_fkey` over the generated
  `supersedes_version_number`).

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
- **Reads**: separate contracts serve operational shop guidance (`GET /api/licensing/shops/{shopId}/notices`),
  commercial account notices and paged billing contacts (`GET /api/billing/accounts/{accountId}/notices`,
  `notice-contacts`), and live capability-filtered provider previews
  (`GET /api/admin/accounts/{accountId}/notifications`, `no-store`, Support redacted).
- **Email delivery**: the outbox worker (`BillingEmail:*`, local Mailpit capture only in Development/Testing
  without credentials) claims due jobs with `SKIP LOCKED`, re-verifies recipient authority, scope and
  threshold under the shared account advisory lock before SMTP handoff, suppresses obsolete reminders with
  recorded reason codes, and records `SmtpAccepted` or `Uncertain` (no automatic retry on `Uncertain`).
  Queued mailbox proofs are Data-Protection-encrypted and require a shared licensing key ring across replicas.
- **Delivery leases** (`NotificationEmailDeliveryPolicy`, Domain): a claim leases a due delivery for 60 seconds
  (expired lease first, then due retry, then pending); an expired `Sending` lease becomes `Uncertain` and an expired
  lease at the fifth attempt `Failed`. Only the live lease token moves `Leased` to `Sending`, `Suppressed`, `Failed`
  or `RetryPending`, and `Sending` to `SmtpAccepted`, `Uncertain`, `Failed` or `RetryPending`; a retry waits
  `30 s * 2^(attempts-1)` and the fifth attempt fails instead. The policy also picks each history event's reason.
  `NotificationEmailDeliveryStore` reads a batch of due delivery keys `(id, account_id)` from the read-only
  `SECURITY DEFINER` `due_notice_email_candidates` (worker scope only, no other column), then for each candidate
  sets that account in scope and locks it with `FOR UPDATE SKIP LOCKED` if it is still due, moving on when another
  worker holds it. It updates only while id, account, token, state and live lease still match, and inserts the
  `notification_email_events` row in the same transaction at the lease clock. The runtime may read, lock, change
  and record history only with `app.notice_email_worker` and the planner context on and the delivery's billing
  account in scope, never after an outcome, and records history only for a change its own transaction made.

### Provider reporting and attention queues (`Reporting`)

All provider reporting endpoints are read-only, `no-store`, run inside repeatable-read transactions
(`InReportingTransactionAsync`), authorize live identity/session capabilities before validating filters or
cursors (`ReportingReadScope`), and page with Data-Protection-signed cursors fenced against live drift
(`409 Reporting.Restart`).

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

- **Context**: `LicensingDbContext` (`Infrastructure/Data`), snake_case naming, one pooled
  `NpgsqlDataSource` built from `LicensingDatabaseOptions` (section `LicensingDatabase`).
- **Mappings**: `IEntityTypeConfiguration<T>` classes in `Data/Configurations` and beside their stores
  (`*Mapping(s).cs`). The EF model covers identity, audit, billing accounts and catalogue tables. Most
  other stores use interpolated SQL through `db.Database` against tables and SQL functions that exist only
  in the migration SQL.
- **Migrations**: one migration, `20261127074702_Baseline`, runs the embedded `pg_dump` script
  `Migrations/20261127074702_Baseline.sql` (tables, functions, triggers, row-level security policies,
  privileges, seed rows). Never edit the script; add new migrations after it. `Down` throws: recreate the
  database instead of reverting.
- **The API never migrates.** `LicensingDbContextFactory` (design time, bundle and the `bootstrap-admin`
  CLI) reads `LicensingMigrationDatabase__*` from environment variables. `Dockerfile.migrate` builds a
  self-contained EF migration bundle image.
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
  listed deliberately. Many baseline triggers still hold rules or write rows; they are being moved to C# and
  removed from those lists one by one. Notice email delivery has moved (see Delivery leases above).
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
| Licensing to merchant | `SignedServiceAssertion.LicensingDelivery`, signed with an Azure Key Vault key through managed identity, or a local key in Development/Testing | `EntitlementPublisher` writes snapshots and commands to the outbox; `LicensingEntitlementDelivery` posts them to the configured merchant origin (section `EntitlementDelivery`) and validates the acknowledgement digest. `QueueDueAsync` also publishes entitlements due for re-verification and due capacity reductions |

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
| `tests/backend/licensing/integration/` | xUnit project `Intelibill.Licensing.Integration.Tests`. Classes are named by slice (`P0106Tests`, `P0212Tests`, …) and split into partials by concern. It references both the licensing and merchant APIs and runs real hosts (`LicensingApiFactory`, `MerchantStartupProbeFactory`) against Testcontainers PostgreSQL (`LicensingPostgreSqlFixture`), with `MailpitFixture` and `FakeRazorpay` as stand-ins. `*BrowserTests.cs` classes launch the Playwright specs with `bun x playwright test` |
| `tests/backend/licensing/browser/` | Playwright specs and configs per slice (`pNN-NN-*.spec.ts`, `playwright.pNNNN.config.ts`) |
| `tests/backend/licensing/acceptance/` | Acceptance criteria per slice (`*.md`), `run-p01NN-browser.sh` runners, `p01-foundation-harness.test.sh`, `p04-enforcement-inventory.tsv` |
| `tests/contracts/licensing/` | Versioned JSON contract fixtures shared with the merchant side (`*-v1.json`) and scenario notes |

Run with `scripts/dev/test-integration.sh --licensing [--filter "..."]` from the repository root (Docker
required). Run targeted filters for the touched area first; run the whole suite only when shared database,
entitlement or delegation seams change. Parallelism and test-host differences are in
[licensing-rollout](../../../../docs/licensing-rollout.md#backend-integration-tests).

## Related Notes

| Document | Topic |
| --- | --- |
| [licensing-rollout](../../../../docs/licensing-rollout.md) | Local stack, ports, databases and identities, configuration keys, CI, per-slice rollout notes |
| [licensing-admin-recovery](../../../../docs/licensing-admin-recovery.md) | Administrator recovery |
| [licensing-p02-05-affiliation](../../../../docs/licensing-p02-05-affiliation.md) | Shop affiliation |
| [licensing-p02-09-status](../../../../docs/licensing-p02-09-status.md) | Access status and deadlines |
| [licensing-p02-10-trials](../../../../docs/licensing-p02-10-trials.md) | Shop trials |
| [licensing-p02-11-trial-extensions](../../../../docs/licensing-p02-11-trial-extensions.md) | Trial extensions |
| [licensing-p02-12-grants](../../../../docs/licensing-p02-12-grants.md) | Complimentary grants |
| [licensing-p02-13-entitlement-delivery](../../../../docs/licensing-p02-13-entitlement-delivery.md) | Entitlement delivery |
| [licensing-p02-14-synchronization-status](../../../../docs/licensing-p02-14-synchronization-status.md) | Synchronization status |
| [licensing-p02-15-cancellation](../../../../docs/licensing-p02-15-cancellation.md) | Scheduled cancellation |
| [licensing-p02-16-cancellation-withdrawal](../../../../docs/licensing-p02-16-cancellation-withdrawal.md) | Cancellation withdrawal |
