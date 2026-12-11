# Merchant Backend Architecture

Scope: the merchant API in `src/backend/intelibill/` only. Other projects are linked, not described:
[licensing service](../../licensing/architecture_doc/architecture.md),
[shared libraries](../../shared/architecture_doc/architecture.md),
[merchant web](../../../frontend/intelibill/architecture_doc/architecture.md).
Coding conventions are in [patterns.md](patterns.md); commands and configuration in the [README](../README.md);
rules for individual features (tills, expiry, cancellation, exports) in
[docs/merchant-feature-rules.md](../../../../docs/merchant-feature-rules.md).

## Purpose

The merchant API is the system of record for a shop's trading. It is an ASP.NET Core API with its own PostgreSQL
database, and it owns:

- merchant identities, sessions and shop memberships (Owner, Manager, Staff);
- the catalogue, stock and batches, purchasing and supplier accounts;
- sales, invoices, returns, customer accounts and payments;
- offline selling from devices and the reconciliation of what they sold;
- reports and accounting exports.

Its callers are the merchant web app and the Android app (`/api/**` and `/hubs/**`), and the licensing service
(`/internal/**`). It does not own billing: licensing decides plans, subscriptions and entitlements, and the merchant
API enforces what it receives.

For a paid plan switch, the checkout relay validates the frozen quote hash, prior paid interval, fresh start preview and
positive charge after credit. Licensing owns the credit calculation and the decision to start the new subscription term.

## Layers

| Project | Holds |
|---|---|
| `Intelibill.Domain` | Entities, value objects, domain events, repository interfaces. No dependencies. |
| `Intelibill.Application` | Wolverine handlers and validators by feature, the error catalogue, ports for infrastructure. |
| `Intelibill.Infrastructure` | `ApplicationDbContext`, mappings, repositories, migrations, stores, workers, external clients. |
| `Intelibill.Api` | Controllers (signed licensing receivers in `Internal/`), SignalR hubs, filters, authentication, startup. |

## Surfaces

| Surface | Prefix | Authentication |
|---|---|---|
| Merchant API | `/api/**` | JWT bearer carrying the session and active shop, checked against the live session on every request. Roles through the `OwnerOnly`, `OwnerOrManager` and `OwnerManagerOrStaff` policies. |
| Realtime | `/hubs/**` | Same bearer token; the connection closes when the token expires. |
| Licensing callbacks | `/internal/**` | `AllowAnonymous` MVC controllers; each reads its bounded raw body and verifies a signed service assertion from licensing before any typed input. See [signed receivers](#signed-receivers). |
| Probes | `/health/live`, `/health/ready` | Anonymous |

## Request pipeline

1. Authentication, then the rate-limit filter, which runs before model validation so a rejected body still spends
   budget.
2. Licence enforcement: every route and handler carries a licence action classification; a suspended shop is
   refused before the controller, and writes check the shop's licence again inside their transaction.
   Enforcement applies whenever `shop_license_states.enforcement_activated_at` is set or
   `Licensing:EnforcementEnabled` (default `false`) is true. When enabled, entitlement projection and the
   activation sweep record `enforcement_activated_at` once per shop, protected against clearing, modification or
   deletion by a PostgreSQL trigger; turning `Licensing:EnforcementEnabled` off pauses further activation
   without releasing already-enforced shops or retained restrictions.
3. The controller sends a command or query through Wolverine, which validates it.
4. The handler returns `ErrorOr<T>`; writes go through repositories and the unit of work.
5. Expected failures become problem responses; unhandled exceptions use the shared
   [safe error path](../../shared/architecture_doc/architecture.md#error-path).

The host maps MVC controllers, SignalR hubs, health checks and, in Development, the OpenAPI document and Scalar; it
maps no Wolverine HTTP endpoints and no business route outside a controller (`MerchantBusinessRouteDeclarationTests`).

### Signed receivers

The fourteen `/internal/**` routes licensing calls are controllers in `Intelibill.Api/Internal/`, one per resource.
They do not dispatch through Wolverine: each action reads the raw body within its contract's limit
(`PrivateIntegrationRequest`), verifies the signed service assertion (`MerchantEntitlementTransport.Verify`), and
only then deserializes the typed input and calls its receiver, which owns the transaction and replay check. Answers
are the same `IResult` writers the contract pins (`Results.Bytes` with a signed proof header, or a bare status), so
MVC formatting, `[ApiController]` and `FileResult` are not used. The global filters must not treat licensing as a
merchant user:

- every receiver controller carries `[DisableRateLimit]`, so no caller's rate budget is charged;
- every action is `AllowAnonymous` and classified once as `LicenceAction.InternalService`, which
  `SuspensionAccessFilter` passes by;
- no action is an `[AuditedRead]` and none returns a `FileResult`, so `AuditedReadFilter` records nothing;
- no action binds a parameter, so MVC reads no form body before the raw-body read.

`ProtectedHistoryAccessLicensingTests.SignedReceivers` checks the filters with a suspended owner's token, checks that
no receiver action binds anything, and pins the closure validation's 409 problem.

## Rules for every workflow

- **Tenancy**: row-level security isolates every shop. The user and active shop are set per transaction from the
  token and never stay on the connection. Background work enters a shop explicitly.
- **Authority**: a token is not authority. Membership and role are rechecked against live data, and authorization
  runs before any replay.
- **Locks**: an operation decides under its locks, taken in one order: idempotency key, offline device,
  reconciliation case, shop licence fence, posting periods (earliest first — return voids lock both the void month and
  the original credit-note month in chronological order; postings carrying forward lock the target month ascending
  too), GST return periods (always after posting periods: postings and reopens take `FOR SHARE` on filed rows, prepare
  and file take `FOR UPDATE` on the target return row — both lock `posting_periods` ascending before
  `gst_return_periods`, so no cycle can form), feature fences, customer or supplier, sales and receipts,
  invoice/credit-note sequence (returns acquire the credit-note sequence after the sale lock and before batch locks),
  store credit notes, stock totals, batches. Waits are bounded; contention answers 409.
- **Idempotency**: a command that moves money or stock carries a client key. The key's record, the change and the
  response commit together; a resend returns the original response. Keys belong to the shop, not the person.
- **Recorded facts**: what has been issued or posted is never edited. A void, return, reversal or correction is a
  new fact, dated when it is made, so a closed period never changes. Issued invoice snapshots use `version: 3`
  (`IssuedInvoiceSnapshot.CurrentVersion = 3`), recording `SupplyClass` and `SaleItemId` on each line and freezing
  the active `TurnoverBand` in `InvoiceSellerProfile` (and on offline `InvoiceLease` reservations; an offline sale
  on a lease without a frozen profile reads the band in force on its business date). Online sales
  always resolve line HSN/SAC from the item or service master and refuse client mismatches (`Sale.HsnCodeMismatch`);
  offline sync preserves the device-printed HSN/SAC and emits a warning when it differs from the master. Regular-seller
  returns that reverse taxable value or output tax on a documented invoice freeze an `IssuedCreditNoteSnapshot`
  (`version: 1`) on `sale_returns`, numbered from `invoice_sequences` under `DocumentNature.CreditNote`. Voiding such a
  return keeps the frozen snapshot, marks `credit_note_status = Cancelled`, and appends positive cancellation rows in
  `gst_outward_lines`.
- **Business time**: there is one clock, read once per operation. A posting stores its business date when written,
  and every dated write checks that its month is open.
- **Outbound calls**: no transaction is held across a network call; outbound messages go through outboxes.

## Money invariants

- **Returns**: per sale line, the active returned quantity never exceeds the quantity sold, and a return is voided
  at most once. A credit note is never both voided and redeemed.
- **Return value**: a return reduces due by no more than the customer owes on that invoice and in total; the rest
  is refunded or issued as a credit note. Its accounting legs always sum to the approved refund, and its tax split
  is fixed when it is recorded.
- **Payments**: a receipt is never edited; a reversal undoes all of it, once. An allocation never exceeds the
  invoice's outstanding amount or the receipt's unallocated amount. Unallocated money stays visible as credit and
  is never applied on its own. A document with active allocations cannot be voided, reassigned or corrected below
  what is allocated.
- **One balance**: an invoice's outstanding amount is its issued due less active returns and allocations, never
  below zero. The account balance always equals the sum of its invoices less unallocated credit.
- **Credit**: every customer is `NoCredit` or `Enforced` with a limit above zero; zero never means unlimited. A
  sale that adds due is decided under the customer lock. Only an owner or manager may exceed an enforced limit, and
  only against the exposure they saw. An offline bill is never refused for credit; a violation posts with a
  reconciliation issue.
- **Sale totals before discount**: `Sale.SubtotalBeforeDiscount` is the sum of each line's pre-tax amount before
  discounts (`PreTaxAmountBeforeDiscount`). `Sale.TotalBeforeDiscount` is the sum of each line's undiscounted
  tax-inclusive price (`SaleItem.GrossAmountBeforeDiscount`: shelf gross `Round(Quantity * SalesPrice)` for
  tax-inclusive taxed lines; `PreTaxAmountBeforeDiscount + Round(PreTaxAmountBeforeDiscount * TaxRatePercent / 100)`
  otherwise), so it includes the tax that discounts remove (`TotalBeforeDiscount - TotalAmount` equals the
  tax-inclusive discount) and matches the undiscounted invoice total across online and offline arithmetic.
- **Tally exports**: the profile extends `shop_tally_settings`, with versioned changes and tenant-scoped
  ledger mappings. An export reads sales, payments, expenses, supplier documents, tills and optional item
  movements in one bounded repeatable-read snapshot. `AccountingVoucherValidator` checks every posting and
  its bill/stock allocations before rendering. Separate UTF-8 TallyPrime envelopes use the configured company
  and names, with entity-derived voucher IDs and immutable party names for tracked exports.
  The tracked operation locks the profile and saves the batch, canonical item hashes and new party names
  atomically. History is tenant-scoped and keeps the original ZIP or XML in `ITenantFileStore`
  (`tally-batches/{shopId:N}/{batchId:N}`, with fallback reads for legacy `bytea` rows) for 90 days of downloads.
  Expense copies created for supplier settlements and till movements already represented by source vouchers
  are excluded. Outside-till refunds and unresolved stand-alone store-credit voids use clearing ledgers.
- **Background export jobs & tenant file storage**: `export_jobs` is tenant-isolated by forced RLS
  (`export_jobs_shop_isolation`). Requests enqueue idempotently per `(shopId, operationKey)`, wake
  `ExportJobWorker` via an in-process channel (backed by a fallback sweep that asks the read-only
  `claimable_export_job_shops` lookup which shops have due jobs, then claims per shop under `ITenantWriteScope`), and
  execute inside a fresh DI scope where single-use `IWorkerSessionScope` establishes `app.active_shop_id` and
  `app.current_user_id` for every query and inner `REPEATABLE READ` snapshot. Eight `IExportStreamingProducer`
  implementations (`Sales`, `ProfitLoss`, `Tally`, `TallyBatch`, `TallyOpeningBalances`, `Gstr1`, `Gstr2b`, `Gstr3b`)
  stream directly into an ephemeral temp file — using bounded-memory page-by-page SAX streaming
  (`IExportReadStore.OpenStreamingSnapshotAsync`) for Sales XLSX, SAX `OpenXmlWriter` for P&L/GSTR-1/GSTR-2B,
  direct stream writers for PDF/JSON/Tally XML & ZIP, and crash-idempotent tracked `TallyExportBatch` creation keyed
  by `batchId = jobId` (with streaming gzip archival to `tally-batches/{shopId:N}/{batchId:N}`). `ExportJobRunner`
  hashes (SHA-256) the temp file, uploads to `ITenantFileStore` (`LocalFilesystem` or `AzureBlob` with Managed
  Identity under `exports/{shopId:N}/{jobId:N}`; Development/Testing may alternatively target local Azurite via
  `FileStorage:ConnectionString` and `FileStorage:CreateContainerIfNotExists=true`, both refused at startup in
  deployed environments), commits `Completed`/`Failed`, and announces via
  `IShopUpdatesNotifier` (`ExportJobCompleted`). While the producer and upload run, `ExportJobLeaseKeeper` renews
  the claim's lease every third of `ExportJobs:LeaseDurationSeconds`, guarded by the claim's attempt number, and
  cancels the run if another worker reclaimed the job; the runner reloads the row and writes the outcome only while
  its claim still holds. On host shutdown the runner returns the job to the queue and gives back the attempt.
  `ExportJobRetentionWorker` finds shops through `expired_export_job_shops`, deletes expired files outside DB
  transactions and transitions rows to `Expired`.
- **GST outward ledger signs**: `gst_outward_lines` stores original invoice lines as non-negative (`≥ 0`), original
  credit-note lines as non-positive (`≤ 0`), and append-only cancellation rows with the opposite sign of the row they
  reverse (while keeping that row's `return_period`). `rate_percent` is always unsigned, so `SUM()` over a period
  produces net figures.

## Persistence

- One PostgreSQL database. The API connects as a restricted role and refuses to start as the schema owner outside
  Development.
- Every table is classified as tenant or global; a test fails on one that is not.
- Rows edited from forms carry row versions, and clients send the version they read.
- The schema starts from one `Baseline` migration. Never edit it and never revert it: recreate the database.
- No business logic in SQL ([maintainability §4](../../../../.agents/rules/maintainability.md)). A test fails on a
  trigger or SQL function that is not listed deliberately.
- GST filing profile revisions (`shop_gst_filing_profile_revisions`) are tenant-isolated and append-only, protected
  from `UPDATE` and `DELETE` by an immutability trigger (`till_reject_fact_mutation`). Other features read the active
  profile or history exclusively through `IGstFilingProfileReader`.
- **Party GST profiles**: registered suppliers require a checksum-valid GSTIN. Its prefix determines the GST state,
  and an optional PAN must match the embedded PAN. Domestic unregistered suppliers have a state and no GSTIN.
  Overseas suppliers use code 96 without GSTIN or PAN. Supplier GSTIN is unique per shop, including inactive rows,
  enforced by a partial unique index. The migration maps recognized legacy state names and codes. An unmatched state
  needs selection on the next edit. The Unassigned system supplier has no GST identity.
  Customers may declare a registration type. A missing declaration derives Regular or Unregistered from GSTIN
  presence. UIN validation checks the format and state prefix. The profile stores UIN separately from GSTIN
  so invoice and offline snapshot inputs keep their existing GSTIN semantics.
- **Party GST lookup evidence**: a successful reviewed lookup commits once under its lookup ID in
  `party_gst_lookup_snapshots` with the newly created customer or supplier. The GSTIN, provider, retrieval time
  and full Finder response are separate from the reviewed fields. A composite foreign key ties the evidence to
  its primary party in the same shop. The response stays out of directory reads and audit payloads.
- **GST outward ledger** (`gst_outward_lines`): tenant-isolated, append-only relational projection written by the
  aggregates (`Sale.AttachInvoiceDocument` → `GstOutwardProjection.ForInvoice`; `SaleReturn.AttachCreditNote` →
  `GstOutwardProjection.ForCreditNote`; `SaleReturn.Void` → `GstOutwardProjection.ForCreditNoteCancellation`) in the
  issuing or voiding transaction; immutable by PostgreSQL triggers (`gst_ledger_reject_mutation` blocks `UPDATE`,
  `DELETE` and `TRUNCATE` with SQLSTATE `23514`). GST reports read only this table.
- **GST return periods** (`gst_return_periods`, `gst_return_period_events`): tenant-isolated per-GSTIN return lifecycle
  (`Open → Prepared → Filed`; `xmin` row version on `gst_return_periods`) and append-only audit log
  (`Prepared`, `Filed`, `PostingReopenAcknowledged`; immutable by `gst_return_period_events_reject_mutation` blocking
  `UPDATE`, `DELETE` and `TRUNCATE` with SQLSTATE `23514`). `IPostingPeriodPolicy` computes `GstReporting`
  (carry-forward `return_period` for registered and other buyers) under the posting fence and enforces
  `AuthorizeGstCancellationAsync` on outward return voids. Inward postings use filed GSTR-3B coverage for the
  recipient GSTIN. They lock their financial and assigned reporting months together in ascending order, then
  recheck the assignment before writing. Filing takes the same financial month rows exclusively before changing
  its status. Return figures plug in through `IGstReturnFiguresSource`.
- **GSTR-1 & IFF reporting**: `Gstr1ReportLoader` reads `gst_outward_lines` under a `REPEATABLE READ READ ONLY`
  snapshot (`IGstReturnReadStore`, keyset-paged in `ExportReadLimits.PageSize` batches and bounded by
  `ExportReadLimits.StatutoryReturnRows`, which is higher than the download limit because a return cannot be narrowed),
  reads offline leases that expired between IST midnights of the period, runs the pure `Gstr1ReportAssembler`
  (B2B, B2CL with dated Notification 02/2024-CT
  threshold, B2CS net of non-B2CL credit notes, CDNR, CDNUR, Table 8 EXEMP, Table 12 `hsn_b2b`/`hsn_b2c`, Table 13
  `doc_issue`, and 12-item pre-filing checklist), and renders deterministic portal JSON (`IGstr1JsonRenderer` + SHA-256
  `X-Gst-Figures-Hash`) and 9-sheet ClosedXML Excel (`IGstr1ExcelRenderer`). `Gstr1FiguresSource` is registered for
  both `Gstr1` and `Iff`, refusing prepare/file with `GstReturn.Gstr1BlockingIssues` when blocking checklist items
  exist. Once `Filed`, `IGstr1SummaryProvider` and exports serve the immutable `FiledFiguresJson` / `FiledHash`
  snapshot via `Gstr1FiledSnapshotParser`.

## Supplier bills and purchase returns

- `SupplierBill` freezes domestic inward invoices and supplier debit and credit notes. One active document
  can use a given normalized number per supplier, financial year and document type. A registered supplier's
  invoices are also checked against its live GST expenses, which are always invoices; its debit and credit notes are
  not. One active bill can link a receipt lot, for the whole received quantity or for no more than the quantity
  received less what was already shipped back. A shorter bill spreads its recoverable ITC over the received units
  less those shipped back; a whole-receipt bill spreads it over every received unit.
- Bill booking writes one original row per line to `gst_inward_lines`. Credit note quantities, document
  values, taxes and ITC are negative. A void preserves the original facts, releases its receipt links and
  projects one sign-reversed row per original row using the void's business date. New bills, bill voids,
  supplier credit notes and GST expenses use the first month from the booking month that has no filed GSTR-3B
  coverage. The booking month and the assigned reporting month must both be financially open. An expense
  correction reverses its original fact in its recorded reporting month and is refused if that return is filed.
  The void requires owner
  authority and is refused when there are active payment allocations or linked supplier adjustments. Tax
  and cess on a reverse-charge document stay on the tax fact and are excluded from the amount due to its supplier.
- After the financial operation key and licence fence, writes lock the relevant posting month, the supplier,
  bill rows in ID order, then receipt lots in ID order. A supplier return credit locks its return row next.
  The cross-origin supplier document lock is taken before inserting a GST document. Return shipments allocate
  their commercial debit-note number after the source locks and before committed stock writes.
- A shipment's `DebitNoteDocument` is an immutable JSON snapshot numbered per shop and financial year with
  the `PDN` display series. For a billed lot it freezes the original invoice reference and prorates the
  original quantities and taxes. Shipment of the goods leaves the inward ledger untouched.
- One acceptance records the supplier's credit notes for all billed groups together. Each group's document total
  equals the accepted credit for that original invoice. For receipt-lot payables, legacy negative ledger
  entries carry the accepted credit and its supplier credit note is the GST evidence. For bill-basis payables,
  each supplier credit note creates a single negative supplier ledger entry shared by its commercial return lines.
  Accepted return-credit notes are part of the return record and refuse direct bill voids.
- Import and SEZ purchases, automatic rule 37 reversals and rule 42/43 apportionment are outside this workflow.

## GSTR-2B reconciliation

- A statement is scoped to shop, recipient GSTIN and its portal month. Each changed upload keeps a new
  current version. The original JSON text and its SHA-256 digest are retained. Parsed lines and case events
  are immutable. Matching is deterministic and persists one result per included document or bill.
- A shop's GSTIN and filing profile select the covering monthly or quarterly GSTR-3B. Writers reserve
  the operation, enter the licence fence and lock that return row before the current import and its cases.
  A filed return refuses writes. Re-import, rematch and case actions save with their operation receipt.
- Supplier GSTIN, normalized bill number, financial year and document kind identify comparable records.
  An exact key can still have tax, date, place-of-supply or reverse-charge differences. Ambiguous candidates
  require review. A pairing survives re-import only when its selected raw document number, IRN, kind and
  assessed facts identify a unique entry in the replacement statement.
- The task 12 seam `IGstr2bItcReadModel` reads claims, portal totals and current import status by
  `Gstr2bPeriodKey`. Ordinary claims require genuine available portal evidence and an eligible, active bill
  of the same supplier GSTIN and tax treatment. Within a QRMP quarter, the earliest eligible monthly
  statement owns the credit regardless of preparation status. Across separate returns, a prepared or filed
  earlier GSTR-3B excludes its prior claims from later returns. RCM evidence is marked separately. Manual
  ineligibility and deferral exclude the affected bill or portal document from the month's claims. Frozen
  book ITC amounts are returned by tax head.
- The worksheet seam reads amendment tax deltas from the portal summary. A section appears in
  `AmendmentsNeedingPortalSummary` when the required summary values are missing or unreadable. The
  reconciliation comparison shows signed uploaded-document values, including the full revised value of
  an amendment. It serves a different purpose from the portal's GSTR-3B comparison figures.

## GSTR-3B worksheet

- Reads signed outward and inward ledger aggregates by shop, GSTIN and assigned reporting month.
  Regular shops use the filing-profile period. The read path shares a repeatable-read snapshot with the
  GSTR-1 comparison loader. Preparation and filing read under the existing return transaction and locks.
- The GSTR-1 comparison adds earlier filed IFF reports once for QRMP. The inward comparison uses the
  combined quarter-end GSTR-2B statement. Missing statements or affected amendment summaries leave
  comparison cells unavailable. Eligible matched book credit is capped by available portal tax per head.
- `Gstr3bWorksheetBuilder` calculates worksheet rows and warnings. When a bill whose credit a filed GSTR-3B
  claimed is voided, the return whose months hold the void's reversal rows takes the frozen claimed amount back in
  4B(2). Each void books its reversal in one month, so a bill is taken back once. Prepared returns do not count:
  filing recomputes their figures, which no longer claim the voided bill. Owner or manager adjustment entries
  are append-only. Reversals offset one earlier entry within the same shop and return period.
  A document-scoped lock serializes RCM offsets and caps them per head across return periods.
- `Gstr3bFiguresSource` produces canonical figures and a SHA-256 digest. It records the set of bills whose
  ordinary ITC contributed to the snapshot. A registration-scoped lock serializes reservation of those
  bills during prepare and file, including out-of-order returns. Preparation and filing store
  each snapshot with its hash. Filing rechecks the prepared hash. Worksheet, Excel and PDF render the
  same current or immutable filed figures.

## Offline selling

A device reserves a range of invoice numbers, sells without a connection and syncs later. The design follows from
the fact that an offline invoice has already been handed to a customer:

- Every submission is stored as received before anything is posted, and is never rewritten, redated or
  renumbered.
- The server recomputes each invoice from its own inputs with the same arithmetic as the web client, pinned by a
  shared contract test, and compares exactly.
- Nothing the device claims (issue time, issuer) is trusted on its own.
- What cannot post cleanly becomes a review case for an owner or manager instead of being dropped.
- Online and offline invoice numbers come from the same sequence, so they never overlap.
- New unregistered receipts sync their original zero-GST arithmetic with the buyer and line particulars from the
  device's issued copy. The server uses the original lease's seller profile, restores the document under the
  original number, and replays the same submission on recovery. The optional particulars and service identity enter
  the request digest only when present. Historical submissions keep their original digest and reconciliation rules.

## Integrations

| Peer | Direction | Rule |
|---|---|---|
| Licensing | Both ways | Contracts are the `V1` types in `Intelibill.Shared.Contracts`. Calls on a user's behalf carry a single-use signed delegation; service calls carry signed assertions over path and body. Entitlement snapshots and change hints only grant what licensing decided. |
| intelliBill GST Info Finder | Outbound | HSN suggestions and GST registration lookup use the same internal service credential. |
| Barcode master API | Outbound | Product lookup by barcode. |
| SMTP, SMS | Outbound | Through encrypted outboxes. |

### Shop GST registration lookup

The merchant API checks the live session and shop-creation eligibility (first-shop account with no membership history,
or authorized active source shop for additional shops) and validates the GSTIN before calling the Finder. The route has
an account rate limit. Only the prefill fields, e-invoicing indicator and a lookup ID reach the browser. The full Finder
response stays in bounded process memory for up to 20 minutes, bound to the account, device session, active source shop
scope (null for first shop), and GSTIN. The merchant API runs one replica. A restart or expired entry requires a fresh
lookup or the manual path.

On Create Shop the command checks that the draft belongs to the session, matches the active source shop scope, and
matches the reviewed GSTIN. The shop aggregate adds the JSONB snapshot to `shop_gst_lookup_snapshots` under the new
shop's transaction-local tenant scope. The response, GSTIN, provider and retrieval time commit with the shop and the
owner's reviewed details. The original response has no browser read endpoint and is excluded from audit capture.

## Realtime

Hubs carry change notices, never records; clients refetch. Each send rechecks the recipient's authority. There is
no backplane, so delivery reaches only clients connected to the replica that sends.

## Audit trail

Merchant audit events are captured into two append-only PostgreSQL outboxes — tenant-isolated `audit_outbox` for
shop-scoped events (forced RLS with the table-owner read clause, `UPDATE` revoked from the runtime role, per-table
autovacuum threshold 5,000) and global `identity_audit_outbox` (`GlobalIdentityData`, `UPDATE` revoked, autovacuum
threshold 5,000) for account and auth events — and shipped periodically off PostgreSQL to immutable WORM Blob storage
plus a 7-day Azure Table search copy for shop events:

- **Transactional capture**: `AuditCaptureInterceptor` writes events into `audit_outbox` (and `identity_audit_outbox`
  for account-scoped events) inside the operation's own `SaveChanges` from three sources: (1) domain events collected
  by `ApplicationDbContext.SaveAndPublishAsync` and mapped via modular `AuditActionMap` providers
  (`IAuditDomainEventMapProvider`) covering sales, returns, credit notes, payments, offline sync/reconciliation,
  purchasing, stock/batches, tills, posting periods, GST returns/GSTR-2B/GSTR-3B, shop members/invitations, and account
  identity (`IdentityAuditActionMapProvider`; events implementing `IAuditOnlyDomainEvent` are audited without being
  published to Wolverine, and domain events clear only after `base.SaveChangesAsync` succeeds — and on conflicted
  entries in `UnitOfWork.ReloadConflictedEntitiesAsync` — so retries preserve non-conflicted events without duplicates;
  cross-shop `GlobalIdentityData` mutations such as member and invitation commands call
  `ITenantWriteScope.EnterAsync(targetShopId)` before saving so RLS allows writing `AuditCategory.Access` events into
  the target shop's `audit_outbox`, carrying the locked target-shop actor role — or the invitee on anonymous onboarding
  — via `ActorOverride`), (2) generic original-versus-current property diffs for master data and shop settings
  classified in `AuditManifest` (`IAuditManifestProvider`; exact EF-model set equality and
  `LogEventRedactor.IsCredentialName` guards enforced by unit tests; no-op `DbSet.Update` emits zero events; each
  event's `ShopId` comes from the entity itself, never `IAuditContext.ActiveShopId`; domain events can suppress
  redundant generic diffs on the same entity), and (3) explicit staging via `IAuditRecorder.Stage` (export jobs, expiry
  policy revisions, licensing callbacks and enforcement sweep) or `IIdentityAuditRecorder.Stage` (sessions, password
  and credential changes, shop switches) inside the write attempt immediately before `SaveChangesAsync`.
  `AuditEventWriter` (with `LogEventRedactorFieldClassifier`) produces version-1 NDJSON (UUIDv7 `id`, credential names
  dropped and counted via `audit.event.fields_dropped`, personal fields recorded as `changed: true` with no values,
  UTF-8 byte bounds of 256 B per string, 32 changes, and 16,384 B per event with `changes` → `summary` → `context`
  truncation order, never throwing into a business save). Failed saves, `ClearChanges`, `RollbackTransactionAsync`, and
  `RollbackToSavepointAsync` clear the buffer and detach unsaved outbox entries; `SavedChangesAsync` clears the buffer
  and detaches saved outbox entries. Actor resolution (`HttpAuditContext` + `IAuditActorScope`) supports `User`,
  `Device`, `Service` (`"licensing"` on `/internal/**` licensing callbacks and activation sweep), `System` workers, and
  per-event overrides. A Roslyn source guard classifies every `ExecuteUpdate*`, `ExecuteDelete*`, and write-verb
  (`INSERT`/`UPDATE`/`DELETE`/`MERGE`/`TRUNCATE`) raw-SQL invocation in an explicit allowlist.
- **Sensitive reads (fail closed)**: global `AuditedReadFilter` inspects every `FileResult` and every successful (2xx)
  non-file report GET decorated with `[AuditedRead(AuditActions.ReportViewed, ...)]` (Profit & Loss, GSTR-1/2B/3B, GST
  outward gaps, customer account, supplier ledger). Every controller HTTP action reaching `File(...)` (directly or via
  a same-class helper) must carry `[AuditedRead]` or `[NotAuditedRead("reason")]` (enforced by a Roslyn source test).
  Unmarked file responses are refused with HTTP 503 (`Errors.Audit.RecordingUnavailable.ToUnavailableResult()`).
  Shop-scoped reads (`Scope = AuditReadScope.Shop`, default) issue a single autocommit `INSERT` into `audit_outbox`
  through `IAuditOutboxWriter` (`ApplicationDbContext.Database.ExecuteSqlAsync`, so `TenantContextCommandInterceptor`
  prepends `set_config` in the same round trip; this bypasses `IUnitOfWork` deliberately because read requests have no
  unit of work to join). Account-scoped billing downloads (`BillingDocument.Downloaded`,
  `PaymentConfirmation.Downloaded`) carry `[AuditedRead(..., Scope = AuditReadScope.Account)]` and write to
  `identity_audit_outbox` through `IIdentityAuditOutboxWriter`. If recording fails, the filter disposes any opened file
  stream, increments `audit.read.recording_failures`, and answers 503 through the safe error path.
- **Scheduled shipping**: `AuditShipperWorker` (`PeriodicTimer` on `Audit:ShipIntervalMinutes`, default 15 minutes)
  runs both `AuditShipper` (shop-scoped) and `IdentityAuditShipper` (account-scoped). For shop events, `AuditShipper`
  asks the read-only `SECURITY DEFINER` lookup `audit_outbox_pending_shops` which shops have pending rows so idle shops
  open no transactions, then per batch (up to `MaxBatchEvents` rows, `MaxBatchesPerShopPerRun` batches) runs two short
  transactions with no transaction held across network calls: tx A reads rows under
  `ITenantWriteScope.EnterAsync(shopId)` and commits; outside any transaction, `AuditBlobArchive` appends one complete
  gzip member per UTC day (split if > 4 MiB) to Hot WORM append blob `{shopId:N}/{yyyy}/{MM}/{dd}.ndjson.gz` (using
  `If-None-Match: *` creation and append-only `blobs/add/action`) and `AuditTableIndex` best-effort inserts entities
  (`PartitionKey = shopId:N`, `RowKey = (MaxTicks - utcTicks):D19_eventId:N`, batches ≤ 100 entities and ≤ 3 MiB, 3
  attempts, 409 per-entity fallback) into daily tables `audit{yyyyMMdd}` within `SearchWindowDays`; tx B deletes the
  shipped ids. Only a Blob append failure retains outbox rows; any Table failure is skipped and counted
  (`audit.table.skipped`) so outbox rows still drain. `IdentityAuditShipper` drains `identity_audit_outbox` per user
  with the same two-transaction pattern (no Table index) into WORM append blobs at
  `audit/accounts/{userId:N}/{yyyy}/{MM}/{dd}.ndjson.gz`, retaining rows only on Blob append failure. Global outbox lag
  (`audit.outbox.lag_seconds`) is published once per tick (0 when idle) with a warning log above
  `LagAlertMultiplier × ShipIntervalMinutes`.
- **Recent feed and Table rebuild**: `GET /api/audit/events` (`OwnerOnly`, `LicenceAction.History`) serves shop-scoped
  events within `Audit:SearchWindowDays` (default 7 days; older ranges fail with `Audit.WindowExceeded`) using an
  MVCC-safe two-phase opaque base64url cursor (`AuditCursor`: `outbox` phase by descending `id` followed by `table`
  phase by descending UTC day and `RowKey`, never embedding shop IDs or Table continuation tokens) with ID-based
  deduplication across the outbox/Table handoff. Viewing the feed records `AuditLog.Viewed` throttled in-process to at
  most once per owner per shop per hour (`AuditLogViewThrottle`). `POST /api/audit/tables/rebuild` (Owner-only, active
  shop) and the `audit-rebuild-table` CLI command (`--from-day`, optional `--to-day`, optional `--shop`) replay daily
  Blob archives back into `audit{yyyyMMdd}` tables (`IAuditTableRebuilder`).
- **Historical archive exports**: `ExportJobKind.AuditSearch` runs through the background export jobs pipeline,
  restricted to `Owner` across request, list, detail, and download (`AuditSearch.Requested` /
  `AuditSearch.ResultDownloaded`), capped at ≤ 366 UTC days per job. `AuditSearchExportStreamingProducer` streams
  multi-member gzip daily blobs directly from `{shopId:N}/{yyyy}/{MM}/{dd}.ndjson.gz`, deduplicating by event ID and
  producing a ZIP bundle (`audit-events.ndjson` + `audit-events.csv`, or single-format CSV/NDJSON) in one blob scan.
- **Startup guardrails**: `AuditOptions` validates on start (`ValidateOnStart`). `Audit:Provider = Disabled`,
  `Audit:ConnectionString`, and `Audit:CreateIfNotExists = true` are strictly refused outside `Development` and
  `Testing`.

## Security invariants

Infrastructure pins IdentityModel's standalone cryptography dependency directly through root Central Package
Management: the transitive minimum can lag security fixes. Do not remove that floor without checking the
current advisories. Deployed runtimes are patched independently of standalone NuGet packages.

- No external identity provider. An account exists only after its owner proves an email address or phone number;
  unproved contact details are never credentials.
- Credentials are stored as hashes, are single-use, and are consumed in the transaction that acts on them.
- Rate limits live in PostgreSQL, shared by all replicas, keyed on values a caller cannot vary. Credential checks
  and message sends fail closed when the limit store is unavailable.
- Features that change money or stock handling ship disabled and are enabled deliberately. Disabling one never
  hides facts already recorded.
- Logs and errors follow the [shared rules](../../shared/architecture_doc/architecture.md#security-invariants).

## Known limitations

- **One time zone**: every shop is on `Asia/Kolkata` and no API changes a shop's zone. Postings take the fiscal
  year from the shop's business date (`FiscalYear.ForBusinessDate`), but invoice-lease reservation and the offline
  issue-time and licence-history checks take it from the IST instant (`FiscalYear.ForDate`). The two agree only
  while IST is the only zone: move them to the shop zone together before a second zone ships.
- **Posting periods**: closing and reopening a month is API-only (`api/posting-periods`); the web app has no screen
  for it.
- **Purchase orders** take whole quantities, although an item can sell in fractional quantities.
- **Profit reports** are recorded-cost trading figures, not a ledger or audited profit. Purchase-tax
  recoverability, service costs and receipt-cost revaluation are not modelled; the report names what it could not
  include through its limitation codes.

## Tests

Unit tests per layer are in `tests/backend/intelibill/unit/`. Integration tests in
`tests/backend/intelibill/integration/` run the real API against Testcontainers PostgreSQL, one database per
test; rules for writing them are in [patterns.md](patterns.md#integration-tests). How to run them is in the
[README](../README.md#build-run-test).

Supplier-payable basis is frozen on receipt. Older open receipt targets remain settleable after switching to bills.
New receipts on bill basis can link to an invoice without a second stock movement. Payments lock their target
documents before reading the outstanding balance. An allocation prevents the source bill from being voided.

Inventory cost has its own owner-selected effective date. For a regular shop, an eligible invoice can reduce
the recorded unit cost of a tax-inclusive lot by recoverable ITC per unit. The cost revision and inward facts
commit with the bill. Sale items freeze the cost at sale, so subsequent billing or voiding leaves previous margins intact.

### PostgreSQL persistence primitives

Mapped-table locking queries use shared LINQ tags with the context's `RowLockCommandInterceptor`, preserving
`FOR UPDATE`, `FOR SHARE`, `FOR NO KEY UPDATE` and `SKIP LOCKED` modes. The interceptor precedes the tenant
command interceptor, so it refuses autocommit locks before tenant SQL can prefix a command. Existing reloads,
transaction boundaries and ID ordering remain at repository call sites. Session-setting helpers use
transaction-local `set_config` only. No-op payment allocation updates still advance `xmin`; a SELECT lock is
not a substitute for that stale-writer fence. Queries that lock only a raw subquery retain that boundary.


### Existing SQL-only persistence records

All 139 application tables are represented in the EF model. The 29 additional catalogue-matched records
under `Data/Records/` exclude their existing tables from migrations, preserving PostgreSQL's deferred
constraints, grants and RLS. The model snapshot includes these mappings without introducing a migration.
`MappedEntitiesMatchPostgreSqlCatalogTests` compares every mapped column against the migrated catalogue,
including nullability, store types and system `xmin`, and checks for pending model changes.

The 28 signed-channel tables use `SignedServiceData`, not a tenant exemption. Their 55 policies are pinned
by `SignedServicePolicyManifest` and independently checked for FORCE RLS, predicate fingerprints, command
kinds, permissiveness and role grants. Migration-owner grants are represented as `<table-owner>` because
the owning login differs between production and isolated tests. Only `rate_limit_buckets` joins the
exempt operational tables. These transport, consent, replay and projection records are explicitly
`NotAudited` in the infrastructure manifest; merchant root actions retain responsibility for their audit.


Read-only privileged lookups and due-work scans use context `DbFunction` mappings, not direct table reads.
Keyless table-valued results under `Data/Functions/` have no table mapping and are explicitly `NotAudited`.
Scalar entry points use a one-row inline EF projection, so they need no tenant-table query root. Mappings
preserve the original function schema and signature; the database still owns permission checks and RLS.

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

GSTR-2B case locking is a bounded, ID-ordered query: the requested limit is part of the database SELECT before
`FOR UPDATE`, not an in-memory cap. This avoids loading or locking cases beyond the reconciliation budget.

## GST Returns registration capability

Shop details and successful tax-profile updates expose `canUseGstReturns`, derived from the saved Regular regime
and a normalized, checksum-valid GSTIN. The GST Returns overview uses the same rule. This flag does not grant
access: membership, role and licence checks remain authoritative. A successful tax-profile declaration
notifies the shop after commit so that active sessions can refresh. Deploy the API field before the web gate.

### Online sales GST mode

Scoped shop details expose `salesGstMode` independently of GST Returns eligibility.
Online preview and posting share one pricing mapping. A saved unregistered seller sets the
effective sales rate to zero before discounts and rounding. Unregistered receipt lines omit HSN/SAC.
Their document snapshot uses the existing Taxable enum value with zero GST and no tax components.
Catalogue data and purchase costs keep their own rules. Offline issuance resolves the same final-price
treatment from its leased seller profile. Sync and recovery normalize line types consistently, and a frozen
receipt requires an unregistered lease. Posting still captures the seller profile and checks issuance eligibility before
allocating a document number. Setup uses the same pricing rule to evaluate the sample without writes.

### Catalogue and receiving in NoGst mode

The stock intake resolver and the bulk/PO line processor preserve item tax defaults when the saved profile
resolves to `NoGst`. New lots store the submitted retail price with zero sales GST. Catalogue edits and
batch price revisions leave existing GST metadata available for conversion. Receipt value and payable
posting use the submitted purchase cost and supplier. The lot's purchase-tax flag and supplier-bill
recoverable tax evidence retain their purchase meaning. Recovery replays the original operation payload.

### GST activation, revision fencing, and catalogue migration

- **Merchant tax-profile revision & series claim**: `shops` persists nonnegative `tax_profile_revision` (default `0`, independent from signed V1 licence `ShopRevision`/`CurrentShopRevision`), `tax_profile_activated_at`, `gst_conversion_revision`, and `offline_cutover_drain_started_at`. Online checkout preview returns `taxProfileRevision`; online sale requests accept optional `expectedTaxProfileRevision` (required once `gst_conversion_revision` is set). `RecordSaleIdempotencyHasher` stays byte-for-byte compatible when `expectedTaxProfileRevision` is omitted and versions the canonical hash (`PayloadVersion = 2`) when supplied. Committed idempotency replay runs before any revision check.
- **Lock ordering**: Online sale posting (`RecordSaleCommandHandler` / `SalePostingContextReader`), offline lease reservation (`ReserveInvoiceLeaseCommandHandler`), offline permit finalization (`OfflineLicencePermitIssuer.IssueWithinAsync`), tax-profile saves (`DeclareShopTaxProfileCommandHandler`), and GST approvals (`SingleSellableGstApprovalService`) follow one acyclic order: `idempotency/device` → `licenceFence (shared)` → `users (FOR SHARE/UPDATE)` → `shops (FOR SHARE/UPDATE)` → `postingPeriod` → `expiryFence` → `till` → `customer` → `invoice_sequences (FOR UPDATE)` → `stock`.
- **Series claim without advance**: `IInvoiceNumberAllocator.ClaimSeriesAsync` runs inside the owner transaction, enforces reserved internal prefixes (`PDN`), document nature, prior receipt/lease prefix use, and cross-shop GSTIN uniqueness, creating the `invoice_sequences` row at `next_number = 1` without consuming a number.
- **Offline cutover drain**: Owner-only `GET/POST/DELETE /api/shops/{shopId}/tax-profile/offline-cutover` reports `draining`, `canActivate`, and conservative `earliestActivationAt` across active unexpired old-profile leases. While draining, new old-profile lease reservations and snapshot permit completions are refused; pre-expiry receipts remain recoverable through historical-lease reconciliation after activation.
- **Single-sellable approval, durable scan & bulk apply**: `SingleSellableGstApprovalService` (`POST /api/shops/{shopId}/gst-approval/{items|services}/{id}`) atomically updates HSN/SAC, supply class, tax rate, and price policy (`KeepSellingPrice` default vs `AddGstToSellingPrice`) with optimistic `xmin` version checks and sets `sales_gst_approved_revision`. Material GST edits invalidate stale approvals while unrelated edits retain them. Durable resumable scans (`gst_catalogue_scans`, `gst_catalogue_scan_rows`) run via `GstCatalogueScanWorker` using `claimable_gst_catalogue_scan_shops` (`SECURITY DEFINER`), `ITenantWriteScope`, `IWorkerSessionScope`, and API-key-only barcode lookups (`authorizationHeader: null`). Authoritative cross-page `preview-apply` and idempotent persisted `bulk-apply` (`gst_catalogue_bulk_applies`) delegate each sellable commit to `SingleSellableGstApprovalService`.
