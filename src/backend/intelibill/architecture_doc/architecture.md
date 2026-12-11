# Merchant Backend Architecture

Scope: `src/backend/intelibill/` only. Peers and conventions:
[licensing service](../../licensing/architecture_doc/architecture.md),
[shared libraries](../../shared/architecture_doc/architecture.md),
[merchant web](../../../frontend/intelibill/architecture_doc/architecture.md),
[patterns.md](patterns.md), and
[README](../README.md).

## Purpose

System of record for a shop's trading: merchant identities, sessions, and memberships (`Owner`, `Manager`, `Staff`); catalogue, stock/batches, purchasing, and supplier accounts; sales, GST documents, returns, customer credit, and payments; offline device leases and sale reconciliation; statutory GST reports and accounting exports.

Callers are the merchant web app (`/api/**` and `/hubs/**`) and the licensing service (`/internal/**`). Licensing owns plans, subscriptions, plan-switch proration credit, and entitlements; the merchant API relays checkout quotes (validating the frozen quote hash, prior paid interval, fresh start preview, and positive balance due) and enforces delivered entitlements.

## Surfaces and request pipeline

- **Merchant API (`/api/**`) & Realtime (`/hubs/**`)**: JWT bearer tokens carry session and active shop IDs, revalidated against the live database session on every request (hub connections close on token expiry). Role policies: `OwnerOnly`, `OwnerOrManager`, `OwnerManagerOrStaff`.
- **Pipeline order**:
  1. Authentication, followed immediately by the PostgreSQL rate-limit filter (before model validation, so invalid bodies still spend budget).
  2. Licence enforcement: every endpoint and handler declares a `LicenceAction` (`LicenceActionClassificationTests`); suspended shops are refused before controllers run, and writes recheck licence state inside their transaction. Enforcement applies once `shop_license_states.enforcement_activated_at` is set (latched one-way by an immutability trigger when `Licensing:EnforcementEnabled` is `true`) or while `Licensing:EnforcementEnabled` is active.
  3. MVC controller dispatches a command or query through Wolverine (FluentValidation + `ErrorOr<T>` handler + `IUnitOfWork`). The host maps no Wolverine HTTP endpoints and no business routes outside MVC controllers (`MerchantBusinessRouteDeclarationTests`).
  4. Expected errors map to problem responses; unhandled exceptions use the shared [safe error path](../../shared/architecture_doc/architecture.md#error-path).

### Signed receivers

The `/internal/**` controllers in `Intelibill.Api/Internal/` bypass Wolverine and MVC model binding:
- Every controller carries `[DisableRateLimit]`, and every action is `[AllowAnonymous]` with `[LicenceAction(LicenceAction.InternalService)]` (skipped by `SuspensionAccessFilter`), never `[ApiController]`, never `[AuditedRead]`, and never returning `FileResult`.
- Actions bind **zero MVC parameters** so MVC never reads a form body before `PrivateIntegrationRequest.ReadAsync` reads the bounded raw body and `MerchantEntitlementTransport.Verify` verifies the signed assertion. Only after verification does the action deserialize typed input and invoke its receiver (which owns the transaction and replay check), returning bare status codes or `Results.Bytes` with a signed proof header.

## Rules for every workflow

- **Tenancy**: row-level security isolates every shop. `app.current_user_id` and `app.active_shop_id` are set transaction-locally from the verified token and never left on pooled connections; background workers enter shops explicitly via `ITenantWriteScope` and single-use `IWorkerSessionScope`.
- **Authority**: tokens are not authority. Membership and role are rechecked against live rows before any idempotency replay.
- **Lock orders** (bounded waits; contention returns `409`):
  - **General posting order**: `idempotency key` → `offline device` → `reconciliation case` → `shop licence fence` → `posting periods` (chronological ascending: return voids lock both void month and original credit-note month ascending; carry-forward postings lock financial and target reporting months ascending) → `GST return periods` (always *after* `posting_periods`: postings and reopens take `FOR SHARE` on filed rows; prepare and file take `FOR UPDATE` on the target return row) → `feature fences` → `customer or supplier` → `sales and receipts` → `invoice/credit-note sequence` (returns lock the credit-note sequence after the sale lock and before batch locks) → `store credit notes` → `stock totals` → `batches`.
  - **Sale, offline lease/permit, tax-profile, and GST catalogue-approval order**: `idempotency/device` → `licenceFence (shared)` → `users (FOR SHARE/UPDATE)` → `shops (FOR SHARE/UPDATE)` → `postingPeriod` → `expiryFence` → `till` → `customer` → `invoice_sequences (FOR UPDATE)` → `stock`.
  - **Member-seat admission order**: `licenceFence` → `users (ascending, revalidating session)` → `shops (FOR UPDATE)` → `invitation` → `membership`.
- **Idempotency**: money and stock mutations require a shop-scoped client key committed atomically with the state change and stored response. On online sales, committed idempotency replay runs before any `expectedTaxProfileRevision` check, and `RecordSaleIdempotencyHasher` preserves legacy byte compatibility when `expectedTaxProfileRevision` is omitted while switching to `PayloadVersion = 2` when supplied.
- **Immutable recorded facts**: posted documents and ledger rows are never edited; voids, returns, reversals, and adjustments append dated compensating facts so closed periods never mutate.
  - Issued invoice snapshots freeze line `SupplyClass`, `SaleItemId`, and seller `TurnoverBand` (offline leases freeze seller profile at reservation; historical leases without one resolve the band active on the business date).
  - Online sales resolve HSN/SAC strictly from item/service masters and reject client mismatches (`Sale.HsnCodeMismatch`); offline sync preserves the device-printed HSN/SAC and emits a warning on mismatch.
  - Regular-seller returns reversing taxable value or output tax on a documented invoice freeze an `IssuedCreditNoteSnapshot` numbered under `DocumentNature.CreditNote`. Voiding that return keeps the snapshot, sets `credit_note_status = Cancelled`, and appends positive cancellation rows to `gst_outward_lines` keeping the original row's `return_period`.
- **Tax-profile series claim & offline cutover**: `IInvoiceNumberAllocator.ClaimSeriesAsync` reserves `invoice_sequences` at `next_number = 1` without consuming a number, enforcing reserved prefixes (`PDN`), document nature, prior prefix history, and cross-shop GSTIN uniqueness. During an offline cutover drain (`offline_cutover_drain_started_at`), new old-profile lease reservations and snapshot permit completions are refused while pre-expiry receipts remain recoverable through historical-lease reconciliation. `GstCatalogueScanWorker` uses API-key-only barcode lookups (`authorizationHeader: null`) and delegates commits to `SingleSellableGstApprovalService` (`xmin`-checked).
- **Business time & outbound calls**: read the clock once per operation; verify the target posting month is open on every dated write; never hold a database transaction across network or blob I/O.

## Money and export invariants

- **Returns and payments**: active returned quantity per sale line never exceeds sold quantity; returns and receipts are voided/reversed at most once; credit notes are never both voided and redeemed. Return accounting legs sum to the approved refund with tax split fixed at recording. Allocations never exceed invoice due or unallocated receipt balance; unallocated credit never auto-applies; documents with active allocations cannot be voided, reassigned, or reduced below allocated amounts. Account balance always equals open invoice dues minus unallocated credit (`>= 0` per invoice).
- **Customer credit**: customers are `NoCredit` or `Enforced` (`limit > 0`; zero never means unlimited), evaluated under the customer lock. Only an Owner or Manager may override an enforced limit against the exact exposure viewed. Offline bills post credit violations as reconciliation issues rather than failing sync.
- **Pre-discount totals**: `Sale.SubtotalBeforeDiscount` sums line pre-tax amounts before discounts; `Sale.TotalBeforeDiscount` sums undiscounted tax-inclusive line amounts (`SaleItem.GrossAmountBeforeDiscount`) so `TotalBeforeDiscount - TotalAmount` equals the tax-inclusive discount across online and offline arithmetic.
- **Tally exports & background export jobs**:
  - Tracked Tally exports read a single `REPEATABLE READ` snapshot, validate every `AccountingVoucher` before rendering, lock the Tally profile to persist batch hashes and immutable party names atomically, and archive output in `ITenantFileStore` (`tally-batches/{shopId:N}/{batchId:N}`, falling back to legacy `bytea` rows). Settlements/movements already represented by source vouchers are excluded; outside-till refunds and standalone credit-note voids route through clearing ledgers.
  - `export_jobs` uses forced RLS; `ExportJobWorker` discovers shops with due work via `claimable_export_job_shops`, claims per shop under `ITenantWriteScope`, streams output to an ephemeral temp file (`TallyExportBatch` uses `batchId = jobId` for crash idempotency), uploads to `ITenantFileStore`, and notifies `IShopUpdatesNotifier`. `ExportJobLeaseKeeper` renews leases guarded by attempt number and cancels reclaimed runs; host shutdown returns in-flight jobs without consuming an attempt. `ExportJobRetentionWorker` (`expired_export_job_shops`) deletes expired files outside DB transactions before marking rows `Expired`.
- **GST outward ledger signs**: `gst_outward_lines` stores invoices as `>= 0`, credit notes as `<= 0`, and append-only cancellations with the opposite sign of the reversed row (retaining its `return_period`) and unsigned `rate_percent`, so `SUM()` yields net period figures.

## Persistence

- Restricted runtime login (startup refuses schema-owner logins outside `Development`); single immutable `Baseline` migration (recreate DB instead of reverting); every table, trigger, and SQL function must be classified in tenant and `SchemaPolicy/` manifests ([maintainability §4](../../../../.agents/rules/maintainability.md)). Exempt tables carrying a `shop_id` column must also be added to the exclusion lists in `scripts/db/verify-tenant-policies.sql` and `scripts/db/bootstrap-environment-databases.sql`. Never mutate batch quarantine directly in SQL (no trigger guards it, only `BatchDispositionService`).
- Shared row-lock tags, transaction-local session helpers, `SingleValueQuery`, and `StatementWriteContext` follow [shared PostgreSQL persistence](../../shared/architecture_doc/architecture.md#postgresql-persistence). `ApplicationDbContext` registers `RowLockCommandInterceptor.Instance` **before** `TenantContextCommandInterceptor` so autocommit lock queries fail before `set_config` can prefix them. No-op payment allocation updates deliberately execute writes to advance `xmin` and fence stale readers; `SELECT ... FOR UPDATE` cannot replace that write fence.
- Signed licensing/billing channel tables are classified as `SignedServiceData` (with forced RLS, grants, and predicate fingerprints verified by `SignedServicePolicyManifest`), never exempted from tenant protection.
- Append-only triggers block `UPDATE`/`DELETE` (and `TRUNCATE` on GST tables) on `shop_gst_filing_profile_revisions` (read solely via `IGstFilingProfileReader`), `gst_outward_lines`, and `gst_return_period_events`.
- **Party GST profiles & lookup snapshots**: supplier GSTINs are checksum-validated and unique per shop including inactive rows (overseas suppliers use state `96` without GSTIN/PAN); customer `Uin` is stored separately from `Gstin` to preserve invoice/offline GSTIN semantics. Reviewed party lookup evidence (`party_gst_lookup_snapshots`) commits atomically with party creation under a composite `(shop_id, party_id)` FK and stays excluded from directory queries and audit payloads.
- **GST return periods & GSTR-1/IFF**: `IPostingPeriodPolicy` locks financial and assigned carry-forward reporting months ascending before `gst_return_periods`, enforcing `AuthorizeGstCancellationAsync` on outward return voids and filed GSTR-3B coverage on inward postings. `Gstr1ReportLoader` reads `gst_outward_lines` under `REPEATABLE READ READ ONLY` (bounded by `ExportReadLimits.StatutoryReturnRows`) plus offline leases expiring between IST midnights; once `Filed`, summaries and exports serve the immutable `FiledFiguresJson` / `FiledHash` snapshot.

## Supplier bills and purchase returns

- **Payable & inventory-cost bases**: supplier-payable basis is frozen per receipt (legacy open receipt targets remain settleable after enabling bill basis; payments lock target documents before reading balances, and active allocations block bill voids). Inventory cost basis has an owner-selected effective date: for Regular shops, an eligible supplier invoice reduces a tax-inclusive lot's unit cost by recoverable ITC per unit in the bill's transaction (spread across received units, or received minus already-shipped-back units on a short bill), while `SaleItem` freezes unit cost at sale so later billing or voiding never alters historical margins.
- **Inward GST projection**: booking writes `gst_inward_lines` (negative on supplier credit notes; reverse-charge tax/cess recorded on tax facts only and excluded from supplier payable); voiding keeps original facts, releases receipt links, and appends sign-reversed rows in the first open month without filed GSTR-3B coverage (expense corrections reverse in their original reporting month and fail if filed).
- **Lock order**: `financial operation key` → `licence fence` → `posting month` → `supplier` → `bill rows (ID order)` → `receipt lots (ID order)` → `supplier return row` (on credit acceptance) → `cross-origin supplier document lock`. Return shipments allocate their immutable `PDN` `DebitNoteDocument` number after source locks and before stock writes without touching `gst_inward_lines`; credit acceptance records one supplier credit note per original bill atomically and blocks direct bill voids.

## GSTR-2B reconciliation and GSTR-3B worksheet

- **GSTR-2B**: scoped to `(shop, recipient GSTIN, portal month)`, retaining raw JSON and SHA-256 per version with immutable parsed lines and case events. Lock order: `operation key` → `licence fence` → `covering monthly/quarterly GSTR-3B return row` (filed returns refuse writes) → `current import` → `reconciliation cases` (applying ID-ordered `LIMIT` in SQL *before* `FOR UPDATE` so rows outside the batch stay unlocked). `IGstr2bItcReadModel` attributes ordinary ITC within a QRMP quarter to the earliest eligible monthly statement regardless of preparation status, while across separate returns a prepared or filed earlier GSTR-3B excludes prior claims.
- **GSTR-3B**: shares a `REPEATABLE READ` snapshot across outward/inward ledgers, GSTR-1 (including prior filed QRMP IFFs), and GSTR-2B (capping matched book credit by available portal tax per head). Voiding a bill claimed by a *filed* GSTR-3B claws back the frozen claimed credit once in 4B(2) (merely *prepared* returns recompute at filing instead). A document-scoped lock serializes and caps RCM offsets per tax head across periods; a registration-scoped lock serializes ordinary ITC bill reservations during prepare and file (including out-of-order returns), and filing re-verifies the prepared SHA-256 figures hash.

## Offline selling

Offline invoices have already been handed to customers, so every sync submission is persisted verbatim before posting and is never rewritten, redated, or renumbered:
- Server and web client share identical invoice arithmetic (pinned by contract tests); device-claimed timestamps and issuers are untrusted; unpostable submissions become owner/manager reconciliation cases rather than being dropped.
- Online and offline leases draw from the same `invoice_sequences` row so numbers never collide. Unregistered offline receipts sync zero-GST arithmetic against the lease's frozen unregistered seller profile.

## Integrations

| Peer | Direction | Boundary |
|---|---|---|
| Licensing | Bidirectional | `Intelibill.Shared.Contracts.V1`: single-use signed delegations for user billing calls; signed service assertions for events, registrations, and entitlement deliveries. |
| intelliBill GST Info Finder | Outbound | Shared `HsnService` key for HSN suggestions and GSTIN lookups. Shop-creation GST lookups cache the full Finder payload in single-replica process memory for 20 minutes bound to `(account, session, sourceShopScope, gstin)` and commit it to `shop_gst_lookup_snapshots` under the new shop's transaction-local tenant scope (never exposed to browser reads or audit payloads). |
| Barcode master API | Outbound | Barcode product lookup. |
| SMTP / SMS | Outbound | Delivered asynchronously from encrypted outboxes. |

## Realtime

SignalR hubs carry identifier-only invalidation notices (never entity payloads); clients refetch over REST, and every send rechecks recipient authority. No backplane is configured (single-replica delivery).

## Audit trail

- **Dual append-only PostgreSQL outboxes**: `AuditCaptureInterceptor` writes shop events to `audit_outbox` (forced RLS, `UPDATE` revoked) and account/auth events to `identity_audit_outbox` (`GlobalIdentityData`, `UPDATE` revoked) inside the operation's `SaveChanges` from domain events, `AuditManifest` property diffs, and explicit staging (`IAuditRecorder` / `IIdentityAuditRecorder`). Cross-shop identity mutations (members, invitations) call `ITenantWriteScope.EnterAsync(targetShopId)` before saving so RLS allows inserting `AuditCategory.Access` events into the target shop's `audit_outbox`. Credentials are dropped and personal fields record `changed: true` without values (`LogEventRedactor` rules).
- **Fail-closed sensitive reads**: global `AuditedReadFilter` inspects every `FileResult` and `[AuditedRead]` report `GET`. Every controller action returning a file must carry `[AuditedRead]` or `[NotAuditedRead("reason")]` (Roslyn-enforced); unmarked `FileResult` actions or outbox write failures dispose any opened stream and return `503` (`Audit.RecordingUnavailable`). Read audits execute a single autocommit `INSERT` outside `IUnitOfWork`.
- **Two-transaction shipping**: `AuditShipperWorker` finds shops with pending rows via `audit_outbox_pending_shops` (`SECURITY DEFINER`) and ships batches without holding a DB transaction across network calls (tx A reads and commits; outside any tx, appends gzip NDJSON to immutable WORM Blob storage and best-effort indexes shop events into daily `audit{yyyyMMdd}` Azure Tables; tx B deletes shipped IDs). **Only** a Blob append failure retains outbox rows; Table failures are skipped so outboxes still drain, and daily Tables can be rebuilt from Blob archives (`audit-rebuild-table` CLI or `POST /api/audit/tables/rebuild`).
- **Startup guardrails**: `AuditOptions` (`ValidateOnStart`) refuses `Audit:Provider=Disabled`, `Audit:ConnectionString`, and `Audit:CreateIfNotExists=true` outside `Development` and `Testing`.

## Security invariants

- No external IdP: accounts require proven email or phone ownership; single-use hashed credentials are consumed in the transaction acting on them.
- PostgreSQL-backed rate limits are shared across replicas on caller-invariant keys; credential verification and message sends fail closed if the limit store is unavailable.
- Money- and stock-altering capabilities ship disabled and never hide previously recorded facts when turned off.
- Logging, tracing, and public problem responses obey the [shared security invariants](../../shared/architecture_doc/architecture.md#security-invariants).

## Known limitations

- **Single time zone (`Asia/Kolkata`) trap**: postings derive fiscal year from the shop's business date (`FiscalYear.ForBusinessDate`), whereas offline lease reservation, issue-time checks, and licence-history checks derive it from the IST instant (`FiscalYear.ForDate`). Both agree only while IST is the sole shop time zone — migrate them together before supporting a second time zone.
- **Posting periods**: closing and reopening months is API-only (`/api/posting-periods`) with no web UI.
- **Purchase orders**: quantities are integers even for items sold fractionally.
- **Profit reports**: recorded-cost trading figures only (no ledger audit, service costs, purchase-tax recoverability, or receipt-cost revaluation; omitted factors are returned via limitation codes).

## Tests

Commands and gates: [README](../README.md#build-run-test). Parallel Testcontainers isolation rules: [patterns.md](patterns.md#integration-tests).
