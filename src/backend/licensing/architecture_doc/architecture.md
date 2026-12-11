# Licensing Service Architecture

Scope: the licensing backend in `src/backend/licensing/` only. Other projects are linked, not described:
[merchant backend](../../intelibill/architecture_doc/architecture.md),
[shared libraries](../../shared/architecture_doc/architecture.md),
[admin web](../../../frontend/licensing/architecture_doc/architecture.md),
[infrastructure](../../../../.tofu/architecture_doc/architecture.md).
Commands, configuration and first-owner setup are in the [README](../README.md).

## Purpose

The licensing service is a separately deployed ASP.NET Core API with its own PostgreSQL database. It owns:

- provider (InteliBill staff) administrator identities, MFA, sessions, capabilities and audit;
- billing accounts, their members, and the shops affiliated to them;
- the plan catalogue and trial policy (draft, publish, retire);
- subscription terms: trials, complimentary grants, temporary access, paid periods, capacity changes, cancellation,
  suspension, closure and reopening (access bases are `Paid`, `Trial`, `Complimentary` and `Temporary`);
- checkout orders, payments (gateway and manual), refunds and billing documents;
- the entitlement snapshots delivered to the merchant API, and the merchant's signed replies.

It has three callers: the admin web (`/api/admin/**`), the merchant API (`/internal/licensing/v1/**`), and
payment gateways (`/api/payments/webhooks/{provider}`). Merchant end users never call it directly.

Boundaries with the merchant API:

- A shop is affiliated to a billing account, and a shop trial starts, only on the shop owner's decision sent by
  the merchant API.
- The merchant reads only the published catalogue.
- Licensing issues no offline permits. It only records the merchant's signed device observations.

## Layers

| Project | References | Holds |
| --- | --- | --- |
| `Intelibill.Licensing.Domain` | none | Entities and pure policies (billing calendar, proration, grace, renewal, quotes, subscription access) |
| `Intelibill.Licensing.Application` | Domain, `Shared.Contracts`, `Shared.Security` (the verified service assertion type) | Wolverine message handlers, the operations workers and handlers call (`*Operation`), validators, store and gateway ports, the error catalogue (`Common/Errors/`) |
| `Intelibill.Licensing.Infrastructure` | Domain, Application, `Shared.Web`, `Shared.Security` | `LicensingDbContext`, migrations, PostgreSQL stores, gateway adapters, entitlement transport, background workers |
| `Intelibill.Licensing.Api` | Application, Infrastructure, `Shared.Web` | MVC controllers, the SignalR hub maps (`Realtime/`), authentication and policies, request gates, the `bootstrap-admin` command |

The API registers Wolverine through the shared `AddInteliBillWolverine` (in-process dispatch only: no transport,
message store, retry policy or transactional middleware, and no database objects). The one failure rule it carries,
FluentValidation's discard of a queued message that fails validation, never applies to `InvokeAsync`. `codegen`
commands are the only JasperFx commands the host accepts, so a failed start still prints only the safe
`Licensing host failed (<type>).` line.

## HTTP to Wolverine

Every business route is an MVC controller that dispatches through Wolverine:
controller → `IMessageBus.InvokeAsync<ErrorOr<T>>(message, token)` → handler in Licensing.Application. A moved route
answers with the status, headers and bytes the route contract pins; the route inventory, bad-input and wire goldens
under `tests/backend/licensing/integration/` hold them and are never re-recorded to make a change pass. What `Program` maps itself
is framework plumbing: the health probes, the SignalR hubs (`BillingChangeHintsHub`, and in `Realtime/` the registered
shop hub of `MapShopRegistrations` and the finance hub of `MapFinanceUpdates`) and the no-store branch for every
`/internal/licensing/v1/customer` answer (`UseCustomerBillingNoStore`). `BusinessRouteDeclarationTests` fails when
anything else is mapped outside a controller in Testing. Development also maps the OpenAPI document and Scalar. Every route carries an authorization policy unless
`licensing-route-protocols.tsv` lists it with the protocol that admits its caller instead (setup proof, sign-in,
invitation token, recovery proof, gateway signature, billing-contact proof, merchant signature or health probe);
`LicensingRouteAuthorizationTests` holds the reason for each protocol. `LicensingHostRegistrationTests` fails if the
host registers the merchant's shop suspension, tenant rate limits or audit storage.

- **Controllers** are sealed `ControllerBase` classes, never `[ApiController]`, with the route, policy and name the
  route contract pins. A policy is named, never inline (the customer
  billing routes' `CustomerBillingDelegation`, the registered shop search's `ProviderShopRegistrationRead`, which holds
  only the capability claim and sits beside `ProviderSubscriptionStatus`). Values bind explicitly (`[FromRoute]`,
  `[FromQuery]`, `[FromHeader]`); a JSON body binds `[FromBody]` on an action marked `[Consumes("application/json")]`,
  while a route that reads its own body (a bounded read, `ReadFromJsonAsync`, a delegation-bound body) keeps that read
  and binds none. Request gates (origin and CSRF, the audited capability gate, proof binding, body limits) stay in the
  action, in their order, before the dispatch. The invitation management actions are the one exception: they dispatch
  `AuthorizeInvitationManagementQuery` before `InvitationRequestGate`, the order the route contract pins, so a request the
  gate refuses has already reached the bus. Moving the gate first would change which 403 wins and which audit reason
  is recorded. Actions return `IResult` through the existing writers (`LicensingProblems`, `Results.Json`), so JSON
  responses use the Minimal API serializer options. `AuditDenial` (listed by
  `AuditDenialRoutesTests`) is an attribute on the action or controller. A route that only answers (the
  `/api/admin/access` business probe, the provider session and pending enrollment views, the sign-in, enrollment and
  invitation acceptance request tokens) is an action that dispatches nothing. A controller takes no store: a gate
  that must read one before any dispatch (the setup origin in `BootstrapRequestGate` and `MfaEnrollmentGate`, the
  provider origin in `InvitationRequestGate`) owns that read. A route mapped only in Development and Testing (the
  refund simulator, the checkout simulator capture) is an action marked `[LocalOnly]`: `LocalOnlyActions` removes it
  from the application model in every other environment, so its path answers as one never mapped
  (`LocalOnlyActionTests`).
  `LicensingControllerConventionsTests` enforces the controller shape.
- **Request adapters**: each kind of caller binds its request through its own adapter before anything is dispatched.
  Merchant-delegated actions use `MerchantDelegationRequest`: `Bind` ties the verified delegation to the account (or
  none, for an actor-scoped call), action, method, path and request ID; `BindEmpty` and `ReadGetProof` add the
  empty-body digest and a request without a body; `ReadBoundBodyAsync` reads the bounded body the digest names;
  `Invalid` and `Respond` write the refusal and the answer. Service-signed deliveries (the shop trial consent, the shop
  affiliation decision) verify their own bearer and read the digest-bound body through `SignedJsonBody`, and write
  their 401 through `LicensingProblems.MerchantProblem`, not the delegation adapter; a delivery whose endpoint carried
  no authorization metadata keeps none on its controller (`ShopTrialDeliveryController`,
  `ShopAffiliationDeliveryController`). The merchant's signed events and shop registrations
  (`EntitlementMerchantEventsController`, `ShopRegistrationController`) stay `[AllowAnonymous]`: each reads the bounded
  raw body through `PrivateIntegrationRequest` and verifies the service assertion for the exact path before decoding,
  then dispatches: an event sends the decoded body, the exact signed bytes and the verified assertion
  (`VerifiedServiceAssertion`); a registration sends the decoded shop and the verified digest. Their bare 204, 400,
  401, 409 and 503 answers, and the catches that turn a JSON error into 400 and a storage failure into 503, stay in the
  controller around the dispatch.
  The payment gateway webhook (`GatewayWebhookController`) is `[AllowAnonymous]` too: it reads the bounded raw body
  itself, before anything is dispatched, and its bare 204, 401, 404, 413 and 503 answers and the storage-failure catch
  stay in the controller. The billing contact proof page (`BillingContactVerificationController`) answers without a
  dispatch; its confirmation keeps the proof budget, the origin check and the bounded JSON read in the action, in that
  order, before it dispatches.
  Provider-admin actions read their caller through `ProviderSessions` and their own gates; the provider payment,
  refund and billing document actions share `ProviderConsoleRequests.Caller` (the pinned console session header),
  `SessionEnded` and `Respond` (the no-store answer).
- **Route names** (an intended difference): an MVC route template has no leading `/`, so the `Route` the safe
  diagnostic writer logs and the request span's `http.route` read `api/admin/accounts/{account:guid}/status`, as
  merchant controller routes already do. No dashboard reads them (the licensing exporter is off).
  `ConvertedRouteDiagnosticsTests` pins the form.
- **Bad input**: controllers answer as Minimal API does, not as MVC does.
  `AddLicensingControllers` binds route, query and header values with Minimal API's parsing (invariant culture,
  case-sensitive enums, a repeated or empty value fails, an absent optional value takes its default), reads no form
  values and runs no MVC model validation. `MinimalApiBindingParityFilter` runs after authentication and
  authorization and before the action: a binding failure answers an empty 400, or 415 for a body media type no
  formatter reads. Where Minimal API throws instead (`RouteHandlerOptions.ThrowOnBadRequest`, on in Development), the
  filter throws the same `BadHttpRequestException` for the safe error middleware. A JSON body reads as deep as a
  Minimal API body (64 levels, against MVC's 32), and an error anywhere in it answers 400.
  `MinimalApiBindingParityTests` sends the same requests to an endpoint and an action in one host, in Testing and in
  Development, and under de-DE.
- **Validation**: a message's FluentValidation validator, if registered, runs before its handler and so before any
  authority check. No dispatched message has one (`ValidatedMessageTypesTests`): handlers validate their input after
  authority, so an unauthorized caller with an invalid body gets the refusal it always got. A message that gains a
  registered validator must keep that order.
- **Messages** are records in Licensing.Application. One that carries a caller, a proof or a payload overrides
  `ToString()` so that none of it is printed.
- **Handlers** are public sealed classes in Licensing.Application named `*Handler`, with a
  `Handle(message, CancellationToken)` method. `LicensingMessaging` adds that assembly to Wolverine's conventional
  discovery, and `WolverineHandlerGraphTests` pins the exact list of handled messages, one chain and one handler per
  message, and that the controllers construct exactly the handled messages. A workflow that is not
  dispatched is an `*Operation`, and its entry points never take the name `Handle`: `FulfilPaidOrderOperation`,
  `ReconcilePaymentOperation` and `ProcessGatewayInboxOperation` run through `RunAsync`,
  `ApplyCapacityIncreaseOperation` and `PrepareBootstrapAdminOperation` (called by the `bootstrap-admin` command)
  through `PrepareAsync`, and `CataloguePublicationOperation` through `PrepareAsync` and `ConfirmAsync`.
  `ReconcilePaymentOperation` also exposes `RunLeaseAsync`, `FulfilPaidOrderOperation`
  exposes `RetryAsync`, and `ApplyCapacityIncreaseOperation` exposes `FundAsync`. `FinanceRevisionOperation` is the
  non-dispatched workflow the finance hub calls through `FinanceRevisionAsync`; it uses `ApplicationClock` and a
  scoped factory registration.
  Licensing.Application references no Wolverine type. Wolverine builds a handler from its constructor in a DI scope of
  its own (never the request's) and ignores service keys: a handler never takes a service that has keyed
  registrations, such as `TimeProvider`, but a registered wrapper (`SubscriptionStatusClocks`, `ApplicationClock` for
  the unkeyed clock, `BillingLookupClock`, `TrialDeliveryClock`, `CheckoutClock` for the checkout clock). It would
  resolve a singleton once into the generated class, so a handler takes a scoped wrapper of one instead
  (`ReportingCursors`, `InvoiceIssuanceTargets`, `AdminCredentialSecrets`, `AdminInvitationMail`), and it would
  construct a public class registered by type itself, so such a dependency is registered by a factory
  (`AuditEvidenceFactory`, `CataloguePublicationOperation`, `CoverageTransferAuthority`,
  `SubscriptionCancellationDetails`, `ClosureProposalViews`, `ClosureMerchantConsent`, the billing document
  validators). An Infrastructure reader a handler needs sits behind an Application port registered from the scoped
  reader (`IBillingChangeStampReader`, `IEntitlementMerchantEvents`, `IShopRegistrationInbox`,
  `IRegisteredShopLookup`).
  A handler whose old call answered null turns it into a catalogue error the controller maps back to the same
  answer (`Errors.ShopRegistration.Conflict`, a bare 409).
- **Splitting a handler class**: a plain handler with several operations becomes one handler per message. What the
  operations shared moves, unchanged, to an internal static class (`CoverageAdminAuthority`, `SuspensionImpacts`,
  `LicenseNoticeProjections`, `AdminRecoveryProofs`, `AdminPasswordCheck`, `BootstrapEnrollments`,
  `InvitationAuthority`, `ShopTrialCapacity`, `ShopClosureDigests`, `BillingDocumentRules`), or, when it reads a
  store, a clock or the merchant API itself, to a collaborator registered by a factory
  (`SubscriptionCancellationDetails`, `ClosureProposalViews`, `ClosureMerchantConsent`,
  `PaymentReviewRecoveryPreviews`, `PaymentConfirmationReads`, `ManualPaymentInputs`, `RefundApprovalReviews`). A
  static helper may take the store its handler already owns as an argument, as
  `BillingDocumentRules.AcceptedOrderAsync` does; it never opens a transaction or saves. The authority helpers `CoverageAdminAuthority`, `ReopeningAuthority`,
  `SuspensionAuthority`, `TrialExtensionAuthority` and `ComplimentaryGrantAuthority` are the explicit locking
  exception: `LockProviderAndAuthorizeAsync` takes provider identity and session locks before any account lock.
  Keep that order when calling them; the remaining static projection/validation helpers take no locks. A store port
  declared in a handler class's file moves to a file of its own (`ICoverageSlotAssignmentStore`,
  `ICoverageReplacementStore`, `ICoverageTransferStore`). A handler that shared a transaction helper opens its own
  transaction in `Handle`, so the transaction stays in the top-level method. Local and parameter names that become
  anonymous-type member names in a digest or audit payload (the suspension and reopening impacts) keep their names, or
  the digest changes. A message whose natural name is already a request body record takes another verb
  (`ConfirmSuspensionCommand` beside the `SuspendAccessCommand` body) or a suffix (`ConfirmManualPaymentCommand`
  beside the `ConfirmManualPayment` body). A class that only forwarded a request to a store is folded into its handler
  (`ConfirmBillingContactProofCommandHandler` checks the standalone proof and calls the store itself).
  Events the route logged under the old handler class's category keep that category by name
  (`ILoggerFactory.CreateLogger`): the recovery events under `AdminRecoveryHandler` and the invitation events under
  `InviteAdminHandler` and `AcceptAdminInvitationHandler` (the names live in `AdminIdentityLogCategories`, pinned by
  `AdminIdentityLogCategoryTests`), the payment webhook events under `ReceiveGatewayWebhookHandler`.
- **Shared request helpers**: `LicensingProblems` (in `Http/`) holds the problem answers several features share:
  the provider console's `Problem` (the request's trace identifier; an unlisted error kind answers 400) and the
  merchant-facing `MerchantFailure` and `MerchantProblem` (`SafeTraceId`; an unlisted error kind answers 503). The two
  families differ, so they are not merged. `ProviderConsoleWrites` (in `AdminIdentities/`) keeps the provider write
  steps (`AcceptAsync`, the origin and CSRF gate; `ReadAsync`, the bounded strict JSON read) and
  `ProviderConsoleRequests` the provider request steps above. `PaymentConfirmationAttachments` writes the
  confirmation download answer, which the merchant-delegated document route shares. `CustomerBillingDelegation`
  keeps the delegation policy and the no-store branch for every `/internal/licensing/v1/customer` response. None of
  them maps a route.
- **Cancellation**: the action passes the token the endpoint passed (`RequestAborted` or `CancellationToken.None`)
  and no timeout argument. A local `InvokeAsync` ignores that argument and applies no execution timeout.
  `WriteAfterDisconnectTests` drops the caller once a durable write has started: a checkout creation or a refund
  request (`RequestAborted`) keeps nothing and its key records it afterwards; an invoice upload
  (`CancellationToken.None`) still commits and its key replays.
- **Failures**: a handler runs once. Its exception reaches `AdminRequestBoundary` and `ExceptionHandlingMiddleware`
  unchanged. The shared `AddInteliBillWolverine` suppresses detailed handler failure logs and exception span events,
  which can print message members and exception text. Queued error-queue summaries still pass through the redactor.
- **Telemetry**: a dispatch starts Wolverine's own activity under the request span, tagged with the message and handler
  type names, and records Wolverine's meters. Licensing's tracer subscribes to the Wolverine source, so the dispatch
  is a span of the request's trace; the meters are not collected. No exporter is configured yet.
- **Generated code**: Outside Development (including Production, Staging and Testing), hosts load the handler classes
  `codegen write` compiled into the API and refuse to start without one. Test hosts compile at run time unless the integration script generated them.
  A generated class takes only the scope factory and locates every dependency from the message scope; it constructs
  nothing but the handler (`WolverineHandlerGraphTests`).

Tests: `tests/backend/licensing/unit/` holds three projects, `Intelibill.Licensing.Domain.Unit.Tests` (policies),
`Intelibill.Licensing.Application.Unit.Tests` (handlers on in-memory stores, the error catalogue) and
`Intelibill.Licensing.Api.Unit.Tests` (`Messaging/`, `Mvc/`, `Http/`, `Observability/`: dispatch, controller shape,
binding parity, problem mapping, telemetry redaction). The Api unit tests under `Messaging/` and the integration classes `WolverineHandlerGraphTests`,
`RefusedRequestsNeverDispatchTests`, `AccountStatusFailuresRunOnceTests`, `ValidatedMessageTypesTests`,
`TwoHostsGeneratedHandlersTests`, `LicensingStartupArgumentsTests`, `ConvertedRouteDiagnosticsTests` and
`AuditDenialRoutesTests` pin this behaviour. `SignedReceiverSuccessTests` pins the success bytes of every signed call
the merchant makes to licensing, and of the same request sent again. `CustomerPaymentsContractTests` pins the
merchant's answers on the checkout, payment, refund request and billing document routes,
`GatewayWebhookContractTests` every webhook answer, and `BillingContactProofContractTests` the proof page and its
confirmation.

## Surfaces

| Surface | Prefix | Authentication |
| --- | --- | --- |
| Provider console | `/api/admin/**` | `ProviderSession`: a host-only cookie carrying an access token that is checked against the persisted session on every request. `BootstrapEnrollment` covers pending MFA enrollment. `ProviderLocalFixture` is refused at startup outside Development/Testing. |
| Provider live hints | `/api/admin/live/finance`, `/api/admin/live/registered-shops` | Provider session plus the matching capability, rechecked while connected |
| Merchant delegation | `/internal/licensing/v1/customer/**` | `MerchantBillingDelegation`: a single-use RS256 assertion from the merchant API |
| Merchant events | other `/internal/licensing/v1/**` receipt paths | `AllowAnonymous`; each verifies a signed service assertion over path and body before any work |
| Merchant change hints | `/internal/licensing/v1/billing-change-hints` | Signed service assertion checked when the connection opens |
| Gateway webhooks | `/api/payments/webhooks/{provider}` | `AllowAnonymous`; the adapter verifies the provider signature. Body limit 64 KiB. |
| Billing contact proof | `/billing-contact/verify` | Anonymous, behind a global PostgreSQL budget |
| Probes | `/health/live`, `/health/ready` | Anonymous |

## Rules for every workflow

- **Locks**: a write runs under the billing-account lock, plus the shop's trial or coverage lock when a shop
  is involved. Eligibility, membership, coverage and state rules are decided in application code under those
  locks; the database backs them only with keys and constraints.
- **Outbound calls**: no SQL transaction is held across a call to a gateway, the merchant API or SMTP. Anything
  read from outside is re-checked under the lock before it is used.
- **Operation keys**: provider writes (catalogue, trial extensions, grants and others) take an operation key, so
  a lost response can be recovered by re-reading the operation.
- **Evidence**: a change is checked against the quote or source row it was made from. Recorded evidence
  (payment confirmations, audit events, catalogue history) is immutable.
- **Payments**: an attempt is pinned to one provider configuration and served only by the adapter matching
  that pin; refunds go out once, through the same pin. Provider profiles hold credential references, never
  secret values.
- **References**: accounts, orders, payments and receipts get permanent readable references (ACC, ORD, PAY,
  MAN, RCT), allocated under uniqueness constraints and frozen at issuance with the labels they describe.
- **Errors**: every expected refusal is a member of the partial `Errors` catalogue in Licensing.Application, one
  nested class per code group, so code `Group.Name` is `Errors.Group.Name`; Infrastructure and Api use the same
  members. Twelve codes answer with more than one message, as they did before the catalogue: each message has its
  own member, and `LicensingErrorCatalogueTests` lists them with the reason and checks one kind, one message and
  one definition for every other code, and that no error is defined outside `Common/Errors/`. The codes of the
  merchant's signed events and receipts have no description, because their receivers answer a bare status. The HTTP
  gates' refusals (request too large, throttled, refused origin or CSRF proof, sign-in unavailable, the console
  boundary's access refusal and its storage-unavailable answer) are catalogue members too; a gate writes a 413 or a
  429 at that status (`LicensingProblems.Problem(context, 413, error)`, `BootstrapHttp.Throttled(..., error)`),
  and the rest through the kind mapping.

A plan switch freezes both package prices, the old paid interval and the unused credit in the accepted quote.
The payment and confirmation use the balance due. The successor records its full package value for future proration.
Fulfilment binds the successor to its predecessor, records a single cutover instant for coverage under the account lock,
and allocates credit against the funding receipts in the same transaction. The retained allocations reduce refundable balances.
If verification arrives after the quote expires or the predecessor ends, verified funds go to review and the old coverage keeps its original end.

## Persistence

- **Mappings**: all 147 application tables have EF mappings. The 118 formerly SQL-only tables use
  catalogue-matched persistence records under `Data/Records/` and `ExcludeFromMigrations()`, preserving
  existing deferred constraints, grants and forced RLS. The keyless closure-consent notice table remains
  a read-only projection. Plain table reads and lock projections use LINQ; privileged function calls
  retain their `SECURITY DEFINER` boundary. Both model snapshots describe the added mappings without
  adding a migration or DDL. `MappedEntitiesMatchPostgreSqlCatalogTests` checks every column, including
  nullability and store types, and refuses pending model changes.
- **PostgreSQL primitives**: mapped identity and catalogue lock queries use the shared row-lock tags and the
  context's registered `RowLockCommandInterceptor`. Locks retain their original modes, acquisition order and
  tracked-row reloads. Transaction-local settings and supported advisory acquisitions use the shared helpers.
  The SMTP account pin remains a physical-session lock across its Sending commit, not a transaction-local lock.
- **Migrations**: the `Baseline` migration's `Down` throws; recreate the database instead of reverting.
- **Row-level security**: stores open the operation's transaction and set the transaction-local settings
  that policies read (`set_config(…, true)`), so commit or rollback clears them before the pooled connection
  is reused.
- **Database logic** follows `.agents/rules/maintainability.md` §4. `SqlLogicPolicyTests` compares every
  trigger and SQL function with the lists in `tests/backend/licensing/integration/SchemaPolicy/`, so a new one
  fails until it is listed deliberately. Report reads run only through `SECURITY DEFINER` entry points, the only
  routines the runtime login may execute.

## Merchant integration

All contracts are the `V1` types in `Intelibill.Shared.Contracts`. The services share no database.

| Direction | Mechanism | Rule |
| --- | --- | --- |
| Merchant to licensing, for a user | Billing delegation assertion: RS256, at most 60 seconds | Action, method, path, request id and body digest must match the request. Membership is authorized and the assertion's `jti` recorded in the operation's transaction, so it is used once. |
| Merchant to licensing, service events | `SignedServiceAssertion.MerchantEvents` over path and body | Acknowledgements, receipts, consents and device observations. Shop registrations use their own `ShopRegistrations` purpose. |
| Licensing to merchant | `SignedServiceAssertion.LicensingDelivery` | Sent through the shared leased HTTP outbox; the merchant's acknowledgement digest is validated. |

- Each purpose has its own keys; a key reused for another purpose is refused.
- Synchronous calls to the merchant use a signed request and a signed reply and treat any fault as unavailable.
- Without a merchant origin or signing key, delivery is disabled rather than attempted.
- A confirmed `Applied` entitlement acknowledgement (`EntitlementAcknowledgementV1`) may include
  `enforcementActivatedAt` (a UTC microsecond instant at or before `appliedAt`). `EntitlementSynchronizationReader`
  reads `enforcementActivatedAt` monotonically across confirmed acknowledgements (never regressing from non-null to
  null), and `SubscriptionStatusProjection` (`observeOnly`) and access reporting (`PropagationV1`) surface that
  confirmed state rather than hardcoding observe-only.

### Billing change stamps and hints

- A billing change marks its account in the changing transaction, so a rollback discards the mark.
- The merchant reads stamps with a short signed GET. Licensing rechecks the live membership on every read, in a
  read-only transaction, and these reads never reach a mutation path.
- On commit, a PostgreSQL `NOTIFY` is relayed to connected merchant replicas. A hint carries identifiers only
  and grants nothing. `LISTEN` needs a session connection, so it does not work through a transaction-mode
  pooler.

Merchant-side enforcement is described in the [merchant backend doc](../../intelibill/architecture_doc/architecture.md).

## Security invariants

Infrastructure pins IdentityModel's standalone cryptography dependency directly through root Central Package
Management: the transitive minimum can lag security fixes. Do not remove that floor without checking the
current advisories. Deployed runtimes are patched independently of standalone NuGet packages.

- Separate database, logins and signing keys from the merchant API. The migrator owns the schema; the runtime
  login holds no schema or role authority, and `/health/ready` fails if it does.
- No public sign-up. Administrators exist only through the bootstrap proof or a platform owner's invitation,
  and hold no business session until MFA enrollment completes. Invitation tokens travel only in the URL
  fragment.
- Credentials at rest: passwords as bcrypt hashes; setup proofs, enrollment, invitation and refresh
  credentials as digests.
- Refresh credentials rotate on every use; presenting a used one revokes the whole session. Refresh never
  extends the absolute session limit or the MFA time.
- Session and capability claims are re-validated against PostgreSQL on every request and again inside write
  transactions. Sensitive writes require recent MFA; catalogue publication confirmation requires a live 6-digit
  TOTP code from the Licensing Manager's enrolled authenticator (`IAdminMfaVerifier.ConsumeTotpAsync`), verified in
  its own transaction before the publication commit transaction (replacing static snapshot hash pinning and
  server-pinned policy version strings while preserving `LocalFixture` vs `Live` environment/mode separation).
- Every `/api/admin` endpoint declares authorization or `AllowAnonymous`; otherwise the boundary answers 403.
  The default policy is `ProviderBusinessAccess`, so a bare `[Authorize]` is never weaker than the business
  routes. Admin and delegated responses are `no-store`.
- State-changing auth routes require the exact provider origin and a CSRF proof.
- Rate budgets live in PostgreSQL and are shared by all replicas. Do not use ASP.NET Core rate-limiting
  middleware: its timers outlive stopped hosts.
- Service-to-service requests are bound to path and body digest, short-lived, and single-use where they
  authorize a user action. Verification failures answer 401.
- Payment secrets never enter the database or the routing API, only configuration references. The payment
  simulator, local mail capture, admin fixtures and loopback HTTP are limited to Development and Testing.
- Dependency failures fail closed: storage faults answer 503; a missing key disables its feature (sign-in,
  MFA, delivery).
- Logs pass through the shared redactor with PII masking on by default. Each host keeps its own Serilog sinks.
- Tracing (`AddLicensingTelemetry`) covers requests, outbound HttpClient calls, EF Core commands and Wolverine
  dispatch, as the merchant API's does. No span keeps a query string: the request span drops `url.query`, and an
  outbound call's `url.full` keeps scheme, host, port and path only. No instrumentation records headers or bodies. The
  shared `SafeSpanProcessor` then drops SQL text, bound values and exception text. No exporter is configured; one added
  later goes after `SafeSpanProcessor`. `LicensingLogSafetyTests` and `LicensingTelemetryRedactionTests` send
  sentinels in bodies, bearer tokens, signed headers, webhook payloads, queries and connection settings and find none in
  logs or spans.
- The OpenAPI document and Scalar reference exist in Development only (`LicensingApiReference`). Routes under
  `/internal` and the payment webhook are left out; other operations describe their admission: named policies for sessions, action-level gates for session-less callers.
- `provider_audit_events` is append-only at the database level.
- A shop registration grants nothing: it creates no affiliation, consent, trial or paid access, and reading
  the directory needs `ShopRegistrationsRead`.

## Tests

Integration tests in `tests/backend/licensing/integration/` run real licensing and merchant hosts against
Testcontainers PostgreSQL. Playwright specs are in `tests/backend/licensing/browser/`, acceptance criteria in
`tests/backend/licensing/acceptance/`, and the JSON contract fixtures shared with the merchant side in
`tests/contracts/licensing/`. How to run them is in the [README](../README.md#build-run-test).

The MVC body/header binding paths are intentionally retained as tested parity infrastructure even though current
controllers read bounded bodies and headers themselves. Probe hosts exercise 415, JSON depth and typed header
binding; a future action must still pass the explicit-source and JSON-consumption conventions before using them.


### Mapped function entry points

Context partials map existing PostgreSQL entry points by `DbFunction`, keeping their exact function names,
schemas, signatures and privilege boundaries. `Data/Functions/` describes table-valued function results;
these keyless results do not create table mappings. Native scalar calls use `SingleValueQuery` as an inline
one-row root rather than misrepresenting a scalar result as a named table column. Both ordinary reads and
existing claim/transition functions retain their original database execution boundary; no function, grant
or RLS predicate is created or changed by the mapping.

### Statement-local record persistence and views

SQL-only operational records are mapped with `ExcludeFromMigrations`; existing read-only views use keyless
`ToView` mappings. Neither adds schema objects. Plain inserts explicitly save their one row through the shared
`StatementWriteContext`, reusing the current connection and transaction without flushing caller tracking or
save interceptors. Existing operation savepoints, lock/read/write order and provider-error classifications
remain in their original stores. Constant defaults use identical CLR values with `ValueGeneratedNever` when
readback would cross INSERT-only runtime grants; database default metadata remains unchanged. Generated
business references are not fetched before the account's owner establishes read authority.

The source-level SQL ratchet covers EF families, ADO command creation/execution, command text, and PostgreSQL
batch commands. Its exact per-member counts reject additions and stale entries. Every retained site carries a
reason; `Pending EF conversion:` is an explicit legacy exception, not a claim that EF cannot express the query.


### Typed transaction policy keys

Infrastructure calls use `LicensingSessionSetting` and `LicensingRlsScope` for existing transaction-local policy
keys. The scope maps only names; it does not infer actors, change values, reorder settings, own a transaction or
add round trips. Timestamp settings retain PostgreSQL's original timestamp text. Existing void function entry
points are mapped natively and projected to a server-side null test, preserving execution without materializing
PostgreSQL void. JSON extraction from legacy string-backed records remains native JSONB extraction and casts.

Registered-shop name-prefix lookup escapes LIKE metacharacters before native normalization and case folding.
Its explicit backslash ESCAPE preserves literal `%`, `_` and `\` even for parameterized patterns; exact-reference
lookup and tuple cursor ordering remain separate branches of the same query.

Boolean function results projected into required consent/approval fields retain their non-nullable contract: an
unexpected SQL NULL fails materialization rather than silently becoming false. WHERE and CASE predicates still
use PostgreSQL's three-valued logic; a NULL predicate does not select a row or choose the true CASE branch.


### CI execution isolation

Each licensing integration shard has its own runner, PostgreSQL fixtures, templates and four-slot pool. Test
classes remain intact, including collection isolation and in-process fixture reuse. A deterministic greedy
assignment weights classes by runnable xUnit discovery entries (a proxy, not measured duration), retains
skipped/explicit classes, and emits exact NUL-delimited class-filter arguments. The workflow checks the
helper's exit status before reading those arguments. Unit and shared projects are never class-filtered.

The missing-generated-handlers process probe runs from a clean source copy in an independent job. Both
shards and that probe feed the same aggregate publication gate; no test is removed to shorten the critical path.
