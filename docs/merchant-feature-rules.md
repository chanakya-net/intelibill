# Merchant feature rules

Rules, limits and operating facts that the code and the architecture docs
([merchant API](../src/backend/intelibill/architecture_doc/architecture.md),
[merchant web](../src/frontend/intelibill/architecture_doc/architecture.md)) do not state. Offline selling has its
own [operating policy](operations/offline-sales.md).

No feature here has accountant or legal approval for a live shop, and none has a mobile workflow.

## Till sessions and counted close

All three switches must be on:

| Switch | Default | Held by |
|---|---|---|
| `TillSessions:Enabled` | `false` | `TillSessionOptions` |
| `TillSessions:AllowedShopIds` contains the shop | empty | `TillSessionOptions` |
| Shop setting, changed by a live Owner with a reason | disabled | `PUT /api/shops/{shopId}/till-settings` |

- `TillSessions:MixedTenderEnabled=true` stops startup. A sale takes exactly one external tender.
- Turned off: sessions, closes, audit and replay of a saved operation by its key stay readable. A write that names
  a till session is refused with `Till.Disabled`; a write that names none posts untracked.
- The shop setting cannot be turned off (`Till.SettingsBlocked`) while the shop has an open session, a variance
  close awaiting review, or an offline invoice the server holds unresolved. The server cannot see invoices still
  queued on devices: the owner checks every device first. One that arrives later is held as a `TillReview` case,
  never posted untracked.

Rules:

- A session is one cashier, one drawer and one shop-local business date. A till has one open session. Handover is
  close, then open. There is no shared drawer, reopening or partial close.
- Recorded UPI, card, bank transfer and cheque amounts are the operator's evidence, not gateway settlement or bank
  reconciliation.
- Staff read and operate only their own sessions. An Owner or Manager acting on another cashier's session gives a
  reason.
- Trading stops when the business date ends. An Owner or Manager closes an overdue session with
  `finalizeOverdue=true` and a reason; it keeps its original business date. Its month must be open: reopen the
  posting period, never redate the drawer or an invoice.
- Expected cash is the opening float plus signed cash movements. A variance needs a reason and is never balanced by
  an automatic entry. A Staff close with a variance waits for an Owner or Manager review, which is appended; the
  close does not change.

| Source | Effect on drawer cash |
|---|---|
| Sale | The paid amount, in its tender. Due and redeemed store credit are separate totals. |
| Customer collection | Plus the receipt amount. Allocations have no effect. |
| Supplier payment | Minus the receipt amount, once. Its linked settlement expense adds no second outflow. |
| Expense, expense correction | The stated tender, or an explicit "no physical movement" for bookkeeping. |
| Reversal, return, return void, cancellation | Only what the operator states was paid or received. |
| Manual cash in or out | Cash, with a mandatory reason. It is not revenue or an expense. |
| Supplier return credit, receipt reversal | None. A payable or stock correction does not prove cash moved. |
| Late offline sale | None. A `TillLatePosting` with `IncludedInCount=false`, shown beside the close. |

- An offline invoice posts into its drawer only while its own same-day session is open. Otherwise an Owner or
  Manager resolves the `TillReview` case with `ReconcileTillSale`: the invoice posts unchanged as a late posting
  and the closed count never changes. While the session is still open this is refused
  (`Till.ReviewNotRequired`): retry the case so the cash enters the count.
- A payment reversal has no operation lookup route. Recover an unknown outcome by resending the same request with
  the same key.

## Expiry-aware selling and quarantine

There is no deployment switch. Each shop has a policy that only an Owner changes, with a reason; an item can
override it. The default (`ExpiryPolicy.Default`) is mode `Ignore`, date not required, sell through the expiry
date, warn 7 days ahead, no override.

`Ignore` is not an off switch:

- A lot with no date is blocked when the policy requires one, in every mode.
- Goods restored by a return or a cancellation are quarantined when they are expired, in every mode.
- Changing the policy never releases quarantine and never rewrites a past decision or document.

Rules:

- Scope is merchant-managed, non-regulated goods. The feature makes no pharmacy or food compliance claim and does
  not vouch for the dates entered.
- `Block` has no override. `Warn` sells expired goods only when overrides are allowed and an Owner or Manager
  approves in their own session. Approval is online only: an offline device refuses the sale.
- An offline sale carries server-issued expiry evidence, valid 7 days (`OfflineExpiryEvidence`). A policy or date
  change made before the invoice was issued invalidates it on sync; a later one does not. Evidence that cannot be
  proved holds the invoice as an `ExpiryReview` case, which has no "post anyway" action.

Quarantine:

- Quarantined goods stay in physical stock and are not sellable. Only an Owner releases or disposes them
  (`POST /api/inventory/batches/{id}/dispositions`).
- Release needs a corrected, valid, unexpired date and a clean policy decision. Goods quarantined as expired are
  never released by changing the date.
- Disposal reduces physical stock and records a stock loss at the lot's recorded cost. It cannot be voided
  (`Expiry.DisposalCannotBeVoided`). Quarantine alone posts no loss.
- A stock count cannot take physical stock below quarantine (`Expiry.QuarantineProtected`). A purchase receipt
  whose lot has quarantine history cannot be reversed (`PurchaseReceipt.QuarantineHistory`).
- Never change quarantine in SQL: no trigger guards it, only `BatchDispositionService`.

Before a shop moves off `Ignore`, an Owner or Manager reads `GET /api/expiry-policies/readiness` (page size at
most 100) and checks missing and expired lots with the merchant. Support gets the same counts from
[`scripts/db/audit-expiry-readiness.sql`](../scripts/db/audit-expiry-readiness.sql); empty output means the shop's
expiry state is missing, not that the shop is ready. Never bulk-fill guessed dates.

## Sale cancellation

Both switches must be on (`SaleCancellationOptions`): `SaleCancellation:Enabled` (default `false`) and the shop in
`SaleCancellation:AllowedShopIds` (default empty). Turned off, a new cancellation answers 503
`SaleCancellation.PostingDisabled`; preview, history, print and replay of a committed cancellation by its key
still work.

Policy `receipt-cash-due/1` corrects a receipt posted by mistake, once and whole:

- Owner or Manager only. The receipt was issued online by an unregistered seller, with no tax and no rounding, in
  the current shop-local month, and that month is open.
- Every line is stock goods on its original lot, and the operator confirms all goods are back in sellable
  condition. There is no partial cancellation and no substitute lot.
- Original due is credited to the customer once. Paid cash is confirmed as handed back; the app moves no money.
- Refused: offline invoices, services, tax documents, another or a closed month, any return history (voided
  returns included), applied credit notes, active collections, and any amount paid by UPI, card or credit.
  Those need a return or an external refund.
- A cancellation cannot be undone or deleted, and issues no replacement invoice. The original receipt stays as
  issued. The `SC-` record and the exports state that it is a commercial cancellation record, not a GST credit
  note.
- Reports keep the original revenue and cost on the issue date and subtract them on the cancellation date.

Before a pilot shop is allowed, an accountant reviews document applicability, cash evidence and the credit rule.

## Guided onboarding

There is no deployment switch. Each shop has a "show on startup" preference, on for a new shop. With it on, a
live Owner who opens the app root lands on `/shops/setup`; other roles and direct links are unaffected. The Owner
can turn it off, and setup stays reachable from the shop menu.

- Readiness means the prerequisites of one walk-in cash sale: a verified owner, business details, a declared tax
  profile and invoice series, and one usable catalogue line. Bank details and viewing the sample are optional.
- Readiness is not permission to sell: checkout still applies every permission, numbering, stock, tax, expiry,
  posting-period and till check.
- The A4 and thermal sample use the saved seller and a real priced line, carry no invoice number, and are marked
  as a sample. Viewing or printing takes no fiscal number and writes nothing.

## Bounded exports and reads

No switch. These limits are deliberate contracts. A request over one is refused with 400 before any detail is
read; no file is ever truncated.

| Bound | Limit | Held by |
|---|---:|---|
| Sales export date window | 366 days | `SalesExportRange.MaxDays` |
| PDF logical rows | 2,000 | `ExportReadLimits.PdfRows` |
| XLSX and Tally XML logical rows | 50,000 | `ExportReadLimits.FileRows` |
| Distinct source records per export | 50,000 | `ExportReadLimits.SourceRows` |
| Customer and supplier directory page | 100, default 20 | directory query validators |
| Directory search text | 200 characters | directory query validators |

- Refusal codes: `Export.PdfRowLimitExceeded`, `Export.RowLimitExceeded`, `Export.ReadLimitExceeded`.
- The limits are engineering caps, not capacity promises. They were not measured under concurrent exports or
  production data, which may need a lower cap or background jobs. PDF and XLSX rendering is one synchronous
  library call that a cancelled request cannot interrupt.
- Directory search is a case-insensitive literal substring: `%`, `_` and backslash are plain characters.
- `GET /api/customers` and `GET /api/suppliers` still return whole unbounded arrays. New callers use
  `/directory` and the by-id routes.

## Tally export

`GET /api/exports/sales?format=tallyXml` returns a `.zip` package (`application/zip`) containing two UTF-8 XML
documents with `tallyprime/1` format markers and accounting version `v2`:

1. `1-masters.xml` (`REPORTNAME = All Masters`) — every ledger master referenced by the period's vouchers (`LEDGER`
   with `NAME.LIST`, `PARENT` and `ISBILLWISEON`). Import first in TallyPrime (**Import → Masters**).
2. `2-vouchers.xml` (`REPORTNAME = Vouchers`) — double-entry accounting vouchers (`VOUCHER` with
   `ALLLEDGERENTRIES.LIST`). Import second (**Import → Transactions**).

Rules and operating facts:

- **Target company:** `GET/PUT /api/shops/{shopId}/tally-settings` stores the optional TallyPrime company name per
  shop (at most 100 characters, no control characters). Owners update it (`BasicShopSetup`); Owners and Managers read
  it (`History`). When configured, both XML files emit `STATICVARIABLES/SVCURRENTCOMPANY`; when blank,
  `STATICVARIABLES` is omitted so TallyPrime imports into whichever company is currently open.
- **Vouchers produced:** `Sales` for invoices, `Credit Note` for returns with a non-zero financial adjustment, and
  `Journal` for return void reversals and `SC-` sale cancellations. Every voucher is validated by
  `AccountingVoucherValidator`; any invalid or unbalanced voucher refuses the whole export. In TallyPrime, enable the
  **Credit Note** voucher type if hidden, and enable **F12 → Allow Cash Accounts in Journals = Yes** when importing
  cash-refund `SC-` cancellations.
- **Signs, party and bill-wise allocations:** debits carry `ISDEEMEDPOSITIVE = Yes` with negative `AMOUNT`; credits
  carry `ISDEEMEDPOSITIVE = No` with positive `AMOUNT`. The party line appears first (`ISPARTYLEDGER = Yes`). Sundry
  Debtors ledgers have `ISBILLWISEON = Yes` and emit `BILLALLOCATIONS.LIST` (`New Ref` on sales, `Agst Ref` on
  returns, void reversals and cancellations).
- **`REMOTEID`:** each voucher carries a stable lower-case UUID `REMOTEID` derived from its source entity — sale
  `{SaleId:D}`, return credit note `{SaleReturnId:D}`, return void reversal `{SaleReturnId:D}-void`, and sale
  cancellation `{CancellationId:D}` — with `ACTION="Create"`. Re-importing an overlapping period is not deduplicated
  automatically; operators should export non-overlapping date ranges.

## GST filing profile

Regular GST shops declare their effective-dated filing frequency (`Monthly` or `Quarterly` / QRMP) and preceding-FY
PAN-level aggregate annual turnover (AATO) band (`UpToFiveCrore` or `AboveFiveCrore`), plus an optional GST
registration date (`Shop.GstRegistrationDate`).

- **Authority:** Owners declare (`PUT /api/shops/{shopId}/gst-filing-profile`, `BasicShopSetup`, refused under trading
  or security suspension); Owners and Managers read (`GET /api/shops/{shopId}/gst-filing-profile`, `History`); Staff
  are refused.
- **Append-only history:** Declarations are stored as immutable revisions (`shop_gst_filing_profile_revisions`,
  guarded by a PostgreSQL `BEFORE UPDATE OR DELETE` trigger and `ExpectedRevision` concurrency check). Earlier
  revisions are never edited or deleted; a correction for an existing start month appends a higher revision for that
  same `EffectiveFrom` date, and the resolver selects the highest revision among equal start dates.
- **Effective-date and statutory rules:** Every `EffectiveFrom` is the 1st of a month, not before the registration
  month (if recorded), and at most 12 months ahead of the shop's current business month. `Quarterly` requires
  `UpToFiveCrore`. Changing frequency (or declaring `Quarterly`) requires a quarter start (1 Jan, 1 Apr, 1 Jul or
  1 Oct), except a shop's first declaration when starting in its registration month. Changing the turnover band
  requires 1 April. Composition and Unregistered shops cannot declare a filing profile; Composition shops may still
  record `GstRegistrationDate` (≥ 2017-07-01, not in the future). Regular shops are not blocked from selling before
  declaring a filing profile.
