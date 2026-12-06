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

## Layers

| Project | Holds |
|---|---|
| `Intelibill.Domain` | Entities, value objects, domain events, repository interfaces. No dependencies. |
| `Intelibill.Application` | Wolverine handlers and validators by feature, the error catalogue, ports for infrastructure. |
| `Intelibill.Infrastructure` | `ApplicationDbContext`, mappings, repositories, migrations, stores, workers, external clients. |
| `Intelibill.Api` | Controllers, SignalR hubs, internal endpoints, filters, authentication, startup. |

## Surfaces

| Surface | Prefix | Authentication |
|---|---|---|
| Merchant API | `/api/**` | JWT bearer carrying the session and active shop, checked against the live session on every request. Roles through the `OwnerOnly`, `OwnerOrManager` and `OwnerManagerOrStaff` policies. |
| Realtime | `/hubs/**` | Same bearer token; the connection closes when the token expires. |
| Licensing callbacks | `/internal/**` | `AllowAnonymous`; each verifies a signed service assertion from licensing before any work. |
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

## Rules for every workflow

- **Tenancy**: row-level security isolates every shop. The user and active shop are set per transaction from the
  token and never stay on the connection. Background work enters a shop explicitly.
- **Authority**: a token is not authority. Membership and role are rechecked against live data, and authorization
  runs before any replay.
- **Locks**: an operation decides under its locks, taken in one order: idempotency key, offline device,
  reconciliation case, shop licence fence, posting periods (earliest first), feature fences, customer or supplier,
  sales and receipts, invoice sequence, credit notes, stock totals, batches. Waits are bounded; contention
  answers 409.
- **Idempotency**: a command that moves money or stock carries a client key. The key's record, the change and the
  response commit together; a resend returns the original response. Keys belong to the shop, not the person.
- **Recorded facts**: what has been issued or posted is never edited. A void, return, reversal or correction is a
  new fact, dated when it is made, so a closed period never changes. Issued invoice snapshots use `version: 3`
  (`IssuedInvoiceSnapshot.CurrentVersion = 3`), recording `SupplyClass` and `SaleItemId` on each line and freezing
  the active `TurnoverBand` in `InvoiceSellerProfile` (and on offline `InvoiceLease` reservations). Online sales
  always resolve line HSN/SAC from the item or service master and refuse client mismatches (`Sale.HsnCodeMismatch`);
  offline sync preserves the device-printed HSN/SAC and emits a warning when it differs from the master.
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
- **Exports**: an accounting export is refused whole if any voucher does not balance. Tally sales exports run
  through `TallyVoucherBuilder` → `AccountingVoucherValidator` → `TallyLedgerBuilder` / `TallyVoucherXmlWriter` /
  `TallyEnvelopeWriter` → `TallyExportPackage`, emitting a deterministic zip (`1-masters.xml`, `2-vouchers.xml`) with
  entity-derived `REMOTEID`s (`{SaleId:D}`, `{SaleReturnId:D}`, `{SaleReturnId:D}-void`, `{CancellationId:D}`) and
  optional `SVCURRENTCOMPANY` from tenant-isolated `shop_tally_settings`.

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

## Integrations

| Peer | Direction | Rule |
|---|---|---|
| Licensing | Both ways | Contracts are the `V1` types in `Intelibill.Shared.Contracts`. Calls on a user's behalf carry a single-use signed delegation; service calls carry signed assertions over path and body. Entitlement snapshots and change hints only grant what licensing decided. |
| HSN finder | Outbound | Answers are validated before use; only non-empty answers are cached. |
| Barcode master API | Outbound | Product lookup by barcode. |
| SMTP, SMS | Outbound | Through encrypted outboxes. |

## Realtime

Hubs carry change notices, never records; clients refetch. Each send rechecks the recipient's authority. There is
no backplane, so delivery reaches only clients connected to the replica that sends.

## Security invariants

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
