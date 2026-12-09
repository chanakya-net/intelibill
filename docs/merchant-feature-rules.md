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

## GST lookup during creation

First-shop creation offers GST lookup, manual registered entry, and creation without a GSTIN. Lookup fills
available fields for the owner to review. The owner confirms e-invoicing applicability separately from the
provider's enablement indicator. Create Shop saves the reviewed fields and, when lookup was used, the original
GST response for that GSTIN in the same transaction.

Add Customer and Add Supplier offer the same lookup and manual entry choices. An owner can create both records
from either form. The reviewed fields carry across, and the supplier needs its address, state, city and PIN and
the customer needs a phone number. A customer created from a supplier starts without credit. Both records and
the original lookup for the form's primary record are saved atomically. Each record has its own subsequent edits.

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
| Distinct source records per export (sales, Tally) | 50,000 | `ExportReadLimits.SourceRows` |
| Outward rows read for a statutory return (GSTR-1, IFF, GSTR-3B outward) | 300,000 | `ExportReadLimits.StatutoryReturnRows` |
| Customer and supplier directory page | 100, default 20 | directory query validators |
| Directory search text | 200 characters | directory query validators |

- Refusal codes: `Export.PdfRowLimitExceeded`, `Export.RowLimitExceeded`, `Export.ReadLimitExceeded`.
- The limits are engineering caps, not capacity promises. They were not measured under concurrent exports or
  production data, which may need a lower cap or background jobs. PDF and XLSX rendering is one synchronous
  library call that a cancelled request cannot interrupt.
- Directory search is a case-insensitive literal substring: `%`, `_` and backslash are plain characters.
- `GET /api/customers` and `GET /api/suppliers` still return whole unbounded arrays. New callers use
  `/directory` and the by-id routes.
- **Background export jobs** (`POST /api/exports/jobs`, `GET /api/exports/jobs`, `GET /api/exports/jobs/{id}`,
  `GET /api/exports/jobs/{id}/file`) are available to Owners and Managers under `History` access. Parameters are
  validated synchronously at request time. Enqueueing is idempotent per `(shopId, operationKey)` and capped at
  `ExportJobs:MaxActiveJobsPerShop` (default `5`) concurrent queued/running jobs per shop. The worker executes
  at most `ExportJobs:MaxConcurrentJobs` (default `1`, range `1..4`) jobs at once, re-verifies live Owner/Manager
  authority before generating output (`ExportJob.RequesterNoLongerAuthorised`), streams all eight export kinds
  (`Sales`, `ProfitLoss`, `Tally`, `TallyBatch`, `TallyOpeningBalances`, `Gstr1`, `Gstr2b`, `Gstr3b`) directly to
  tenant-scoped file storage (using bounded-memory page-by-page SAX streaming for Sales XLSX and crash-idempotent
  tracked Tally batches keyed by job ID) for `FileStorage:ExportRetentionHours` (default `168` hours / 7 days,
  range `1..192`, within the 8-day storage lifecycle for exports), and pushes an `ExportJobCompleted` SignalR notice on `Completed` or `Failed`.

## Tally export

Owners and Managers use **Reports → Tally Export** for Masters, Vouchers, All, export history and one-off opening
balances. Owners set the target company and can map ledgers, choose a walk-in debtor, or group sales by GST rate.
Accounts-only is the default. Item mode adds units, stock masters, lot allocations and stock journals.
An item-mode voucher export requires receiving evidence linked to posted supplier bills in the selected period.

- **Import order:** extract the All ZIP and import `1-masters.xml` before `2-vouchers.xml`. Set up the company,
  financial year, matching GST registration and bill-wise tracking in TallyPrime. For stock, enable batches and
  create the selected godown. Enable Cash Accounts in Journals when the sample contains cash adjustments.
- **Debits and bills:** debits have negative `AMOUNT` and credits have positive `AMOUNT`. Bills open with
  `New Ref`, settlements use `Agst Ref`, and recorded unallocated amounts use `On Account`. Tax components
  come from posted evidence. Every voucher passes validation before any bytes are returned.
- **Cash and clearing:** supplier settlements and till source vouchers each carry their own money once. An
  external refund without a recorded payout stays in refund clearing. A stand-alone store-credit void without
  refund evidence uses Store Credit Void Clearing for accountant review. Unknown historical tender requires an explicit mapping.
- **Tracking:** Only new or changed compares each selected master and voucher to the latest exported identity for
  that shop and Tally company. A changed voucher emits `Alter`, a previously exported in-place void emits `Cancel`,
  and a recorded reversal keeps its own voucher. History records file generation. Check TallyPrime's result before
  the next incremental file and re-download the original from history if the earlier import needs to be repeated.
  If the company already has files from the retired sales export, verify overlapping voucher IDs and ledger names
  in a backup company before importing the first tracked file.
- **Bounds:** exports share the 366-day window and 50,000 source/output limits. A start after the end is refused with
  `Export.InvalidDateRange`; a range over 366 days with `Export.DateRangeTooLong`. Opening balances are a `POST`
  (the export records a batch and freezes party names), take an as-of date and use the same row limits. Party balances include open bill allocations and on-account balances. Cash uses the
  latest counted close for each till through the cutoff, and bank openings are zero. Item-mode opening includes
  reconstructable batch quantities and stock value. Use a fresh company or back up existing balances before import.
- **History:** the original file is available for 90 days. A periodic cleanup removes expired file bytes and keeps
  batch and change metadata.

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

## GST outward ledger gaps

- Every invoice issued by a GST-registered shop (Regular or Composition) projects its lines into `gst_outward_lines`
  atomically when the document is attached; unregistered receipts produce no ledger rows.
- Snapshot-less offline sales posted by a GST-registered shop are listed as GST gaps
  (`GET /api/gst/outward-ledger/gaps`) alongside their open `DocumentReview` reconciliation case and must be resolved
  before a GST return is prepared. Documented sales missing projection rows are repaired via the idempotent owner
  backfill (`POST /api/gst/outward-ledger/backfill`).

## GST credit notes from sale returns

- **When a note issues:** A sale return on a Regular-seller documented invoice that reverses taxable value or output tax
  issues one frozen statutory GST credit note (`IssuedCreditNoteSnapshot`) on `sale_returns` and projects negative rows
  into `gst_outward_lines` atomically in the return transaction. Composition sellers, unregistered sellers,
  snapshot-less legacy sales, zero-refund returns and purely commercial (non-tax) adjustments do not issue a GST credit
  note. A spendable customer balance issued from a return is a **store credit voucher** (`CreditNote`), distinct from the
  statutory GST credit note.
- **Series and numbering:** Each shop configures `creditNoteSeriesCode` alongside its tax profile (default `CN`, up to
  4 uppercase ASCII letters/digits, must differ from `invoiceSeriesCode` — otherwise `TaxProfile.SeriesCodesMustDiffer`).
  Credit notes draw sequential numbers (`{series}/{YYZZ}/{000001}`) from `invoice_sequences` tagged with
  `document_nature = 'CreditNote'`. Attempting to allocate a credit note on an invoice series (or vice versa) fails with
  `Invoice.SeriesNatureConflict`.
- **Statutory time limit:** Under CGST Section 34(2), a GST credit note can be issued only on or before 30 November
  following the end of the original invoice's financial year. Later returns are refused before stock or numbering
  changes with `GstCreditNote.TimeLimitExpired` (carrying `lastIssueDate` and `invoiceFiscalYear`).
- **Voiding a return with a credit note:** Both the void's business month and the credit note's original month must be
  open; if the original month is closed, the void is refused with `GstCreditNote.OriginalPeriodClosed`. When allowed,
  voiding preserves the frozen credit-note document, sets `credit_note_status = Cancelled`, and appends positive
  cancellation rows to `gst_outward_lines` in the credit note's original `return_period` (`reverses_line_id` pointing to
  each original row).
- **Document read endpoint:** `GET /api/sales/returns/{saleReturnId}/credit-note` (`History`) returns the frozen credit
  note and its `Issued` or `Cancelled` status; `GET /api/sales/{saleId}` includes a `gstCreditNote` summary on each
  active return.

## GST return periods

Regular GST shops track each return period (`Gstr1`, `Iff`, `Gstr3b`; `Month` or `Quarter` from the filing frequency in
force on `period_start`, defaulting to `Monthly` when no revision is declared) per GSTIN. Composition and unregistered
shops are marked `applicable: false` (`periods: []`).

- **States:** `Open → Prepared → Filed`. A period can be prepared only after its last day has passed
  (`GstReturn.PeriodNotEnded`) and may be re-prepared while `Prepared`. Filing requires the `Prepared` state, a matching
  64-hex SHA-256 figures hash (`GstReturn.FiguresChanged` if outward figures changed since preparation), a valid
  15-character GST portal ARN (`GstReturn.ArnInvalid`), and a `filedOn` date strictly after `periodEnd` and not in the
  future (`GstReturn.FiledOnInvalid`). `Filed` is terminal in phase 1 (`GstReturn.AlreadyFiled`); there is no un-filing
  API.
- **Authority and idempotency:** Owners and Managers read (`GET /api/gst-returns/periods`,
  `GET /api/gst-returns/{returnType}/{period}`, `History`); only a live Owner can prepare or file
  (`POST /api/gst-returns/{returnType}/{period}/prepare`, `POST /api/gst-returns/{returnType}/{period}/file`,
  `SourceCorrection`, `GstReturn.OwnerRequired`). Both write endpoints are idempotent by `operationKey` through
  `IFinancialOperationExecutor`.
- **Closing posting months on filing:** Filing `Gstr1` or `Gstr3b` closes every still-open posting month covered by the
  period in the same transaction (recording the return type, period and ARN on `posting_period_events`). Filing `Iff`
  does **not** close the posting month because B2C documents of that month remain reportable in the quarterly GSTR-1.
- **Reopening a filed posting month:** `POST /api/posting-periods/{period}/reopen` is API-only and accepts
  `acknowledgeFiledReturn` (default `false`). When any filed GST return covers the month, reopening without
  acknowledgement is refused with `GstReturn.PostingMonthFiled`. With `acknowledgeFiledReturn: true`, the posting month
  reopens and an immutable `PostingReopenAcknowledged` event is appended to each covering filed GST return; the filed
  return itself remains `Filed` and its frozen figures never change.
- **Carry-forward rule:** Under the posting fence, every newly attached outward invoice or credit note receives the first
  month `t ≥ doc_month` whose covering outward return for the buyer scope (`Registered` vs `Other`) is not `Filed`.
  Under QRMP, filing `Iff` for month 1 or 2 carries forward late `Registered` (B2B/CDNR) documents to the next month
  while `Other` (B2C/CDNUR/exempt) documents remain in the open quarter. Filing a quarterly `Gstr1` jumps late documents
  to the first month of the next quarter. Carried-forward rows keep their original `doc_date` and are counted on the
  receiving return period.
- **Credit-note void refusal:** Voiding a sale return whose statutory GST credit note sits in a `Filed` covering outward
  return (`Gstr1` or, for a QRMP registered buyer, `Iff`) is refused with `GstReturn.DocumentInFiledReturn`, even after
  an acknowledged posting-month reopen.

## GSTR-1 and IFF report

Regular GST shops inspect and export outward return figures from `gst_outward_lines` (never from `sales` directly) for
`gstr1` (monthly or quarterly) and `iff` (QRMP months 1 and 2). Composition and unregistered shops are refused with
`GstReturn.NotRegularTaxpayer`.

- **Endpoints & exports:** Owners and Managers read `GET /api/gst-returns/{returnType}/{period}/gstr1` (`History`) and
  download `GET /api/gst-returns/{returnType}/{period}/gstr1/export?format=json|xlsx` (`History`), which returns
  `GSTR1_{gstin}_{fp}.json|xlsx` (or `IFF_{gstin}_{fp}.json|xlsx`, with `fp` = `MMYYYY` of the period's ending month)
  and exposes the canonical SHA-256 hash in `X-Gst-Figures-Hash`.
- **Snapshot & limits:** Reads run in a `REPEATABLE READ READ ONLY` transaction, capped at
  `ExportReadLimits.StatutoryReturnRows` (300,000 outward ledger rows, enough for a busy QRMP quarter; a return cannot
  be narrowed like a download; `Export.ReadLimitExceeded` beyond it) and paged in `ExportReadLimits.PageSize` (1,000) keyset batches.
  Once a period is `Filed`, summary and exports serve the immutable `FiledFiguresJson` / `FiledHash` snapshot.
- **Pre-filing checklist & prepare lock:** Blocking items (`SnapshotlessSales`, `UnprojectedSales`, `MissingHsn`,
  `InvalidBuyerGstin`, `GstinChangedInPeriod`) refuse `prepare` with `GstReturn.Gstr1BlockingIssues` while draft
  summary and exports remain downloadable. `PeriodNotEnded` marks the summary `isDraft: true` and refuses `prepare` with
  `GstReturn.PeriodNotEnded`. Warnings (`NeedsClassReview` for pre-v3 0% lines defaulted to `Exempt`,
  `CreditNoteTimeLimit`, `NumberingGaps`, `PreviousPeriodNotFiled`) and informational items (`CarriedForward`,
  `RefusedSupplyTypes`) surface in the checklist without blocking preparation.

## Supplier bills, payables and inventory cost

A shop can record domestic supplier invoices and supplier debit or credit notes from the supplier’s printed
document. Each line may refer to a receipt lot. A standalone line requires no stock movement. Booking saves
the tax and ITC amounts with the bill. On a reverse-charge purchase the supplier payable excludes government-paid GST and cess.

Receipt lots are the default source of supplier balances. An owner can switch the shop permanently to bill-based
settlement. Existing receipt balances remain payable as receipts. Goods received under the new setting appear as
unbilled receipt value until billing posts the supplier balance. Payments can settle the old receipts and the new
bills. A bill with active allocations must have those allocations reversed before an owner can void it.
A linked lot refuses receipt-level cost correction, void or supplier reassignment. An allowed bill void posts the
opposite inward figures in the open void month and releases the lot. Previously filed figures remain intact.

Shipping a supplier return freezes the commercial debit note. When the supplier accepts a return of billed lots,
record one supplier credit note per original invoice in the same acceptance. The return’s settlement basis determines
which entry adjusts the payable. Recording an expense with GST uses the same supplier document identity check as
recording a bill. Correcting a GST expense reverses its original inward entry before writing its replacement.

Regular shops may opt into excluding recoverable GST from inventory cost. For linked tax-inclusive lots, an eligible
bill adjusts the unit cost used by subsequent sales and records a price revision. Voiding the bill restores the basis
for subsequent sales. Each completed sale retains the cost it used at posting.

## GSTR-2B reconciliation

Owners and managers import a closed month's GSTR-2B portal JSON for the active GST registration. A repeated
upload of the current file returns that version. An updated statement produces a new version and retains the
old one. Once the covering GSTR-3B is filed, importing, rematching and case changes are refused.

Book changes are surfaced on the reconciliation summary. Use **Rematch** to recalculate outcomes. The
reviewer can link genuine evidence, record and link a new supplier bill, mark credit ineligible, defer it
or flag the supplier. Deferral leaves credit pending for a later month's reconciliation. Each action has an
audit event. A confirmed link stays with the exact portal evidence selected by the reviewer. IMS advice is
exported for review and applied independently on the GST portal. Reverse-charge records have no IMS action.
## GSTR-3B worksheet

The worksheet is available to owners and managers of Regular GST shops. It shows books, available portal
comparison figures and exact differences. QRMP uses the single combined quarter-end GSTR-2B statement.
Without a statement, comparator cells are unavailable. Books ITC uses eligible reconciled evidence and
held amounts remain visible separately.

For reverse charge, the books liability remains visible even if required self-invoice details are missing.
For 4A(3), select the eligible bill or expense and enter its GST portal offset reference in the period
claiming the credit. The adjustment cannot exceed the document's remaining eligible tax per head after
offsets in any return period. An adjustment or reversal keeps its actor, timestamp and reason. If it changes the prepared figures, the owner prepares again before recording external filing.
After filing, the snapshot remains frozen and adjustment writes are refused. Excel and PDF use the same
snapshot and comparison as the worksheet.
