# GST Invoice Capability Matrix

**Review 1** received owner acceptance on 2026-12-06 after an AI statutory and technical review.
**Review 2** received owner-authorized AI sign-off for the revised implementation scope on 2026-12-07
under AI-REVIEW-2-2026-12-07. The owner reports that TallyPrime import works. Formal accountant approval,
native GST report classification and repeat-import verification remain open.

## Seller profile (declared by the shop owner)

| Regime | GSTIN | E-invoice attestation | Documents issued |
|---|---|---|---|
| Not declared | n/a | n/a | None: sales and offline ranges are refused |
| Regular | Required, checksum-valid, prefix = state | Below threshold or Exempt | Tax invoice / Bill of supply / Invoice-cum-bill of supply |
| Regular | Required | Required (IRN applies) | None: refused until an IRP integration exists |
| Composition | Required, checksum-valid, prefix = state | n/a | Bill of supply, intrastate only, no tax |
| Not registered | Not allowed | n/a | Receipt, no tax |

## Party GST profiles

Supplier profiles capture Regular, Composition, SEZ, Unregistered and Overseas registrations. A registered Indian
supplier needs a GSTIN and uses its registered state code. An unregistered domestic supplier needs a state, and an
overseas supplier uses foreign-country code 96. The app checks format and checksum locally. [GST Portal offline
utility guidance](https://tutorial.gst.gov.in/downloads/gstr6offlineutility.pdf#page=7)

Customer profiles can record Regular, Composition, SEZ, or a UIN holder. A customer without an explicit choice is
treated as Regular when a GSTIN is present and Unregistered when the identifier is blank. UIN validation uses a
15-character identifier with a GST state prefix. [CBIC guidance on UINs](https://cbic-gst.gov.in/pdf/press-release/CBEC_Press_Release_dt_13.11.2017_on-UIN_of_Foreign_Diplomatic_Mission%26UNO.pdf#page=1)

UIN capture is available in the customer profile. UIN-bearing invoices and UIN-specific return treatment require
separate implementation.

The profiles supply identity and classification for later ITC review and GSTR-3B table 3.2 work. That reporting
scope remains subject to Review 2.

## Worked examples (seller in Karnataka, 29)

| # | Case | Lines | Document | Tax components | Total |
|---|---|---|---|---|---|
| 1 | Regular, walk-in, counter sale | ₹100 taxable @ 18% | Tax invoice | CGST 9% ₹9 + SGST 9% ₹9 | ₹118 |
| 2 | Regular, place of supply Tamil Nadu (33) | ₹100 @ 18% | Tax invoice | IGST 18% ₹18 | ₹118 |
| 3 | Regular seller in Chandigarh (04) | ₹100 @ 18% | Tax invoice | CGST 9% ₹9 + UTGST 9% ₹9 | ₹118 |
| 4 | Regular, odd paisa | ₹0.28 @ 18%, tax ₹0.05 | Tax invoice | CGST ₹0.03 + SGST ₹0.02 | ₹0.33 |
| 5 | Regular, mixed, unregistered buyer (Rule 46A) | ₹100 Taxable @ 18% (HSN 8471) + ₹50 Exempt @ 0% (HSN 1006) | Invoice-cum-bill of supply | CGST ₹9 + SGST ₹9 on ₹100; ₹50 exempt | ₹168 |
| 6 | Regular, all exempt | ₹50 Exempt @ 0% (HSN 1006) | Bill of supply | None | ₹50 |
| 7 | Regular, registered buyer (GSTIN 29…) | ₹100 @ 18%, HSN 8471 | Tax invoice with buyer name, address, GSTIN, state | CGST + SGST | ₹118 |
| 8 | Regular, registered buyer in Tamil Nadu, counter sale | ₹100 @ 18% | Tax invoice | CGST + SGST (place of supply is the counter) | ₹118 |
| 9 | Composition | ₹80 @ 0% | Bill of supply + "composition taxable person, not eligible to collect tax on supplies" | None | ₹80 |
| 10 | Not registered, online or under a usable offline lease | Saved selling price ₹100, legacy rate 18%, eligible discount ₹10 | Receipt + "not registered under GST" | None | ₹90 |
| 11 | Regular, service to a registered buyer in Tamil Nadu | ₹100 @ 18%, SAC 998719 | Tax invoice, place of supply 33 (the recipient's location) | IGST 18% ₹18 | ₹118 |
| 12 | Regular, service to an unregistered buyer, no state on record | ₹100 @ 18% | Tax invoice, place of supply 29 (the seller's location) | CGST + SGST | ₹118 |

Place of supply, when the cashier does not state one: goods handed over at the counter are supplied in the
seller's state; services go to the recipient's recorded state (the GSTIN's for a registered buyer), else the
seller's. A stated place of supply is used as given.

## Refused (no number is taken, nothing posts)

| Case | Code |
|---|---|
| Profile not declared | `Invoice.TaxProfileRequired` |
| E-invoice required | `Invoice.EInvoiceUnsupported` |
| Composition or unregistered document with positive effective tax at issuance | `Invoice.CompositionCannotCollectTax` / `Invoice.UnregisteredCannotCollectTax` |
| Composition interstate supply | `Invoice.CompositionInterstateUnsupported` |
| Place of supply outside the domestic codes (96 export, 97 other territory) | `Invoice.PlaceOfSupplyInvalid` |
| Registered buyer without name or address; unregistered buyer without name, address and state at ₹50,000 taxable or more | `Invoice.BuyerDetailsRequired` |
| Regular line (except `NonGst`) without a 4/6/8-digit HSN/SAC (AATO ≤ ₹5 Cr or undeclared) or 6/8-digit HSN/SAC (AATO > ₹5 Cr or e-invoice exempt) | `Invoice.HsnRequired` |
| Regular 0% line left as `Taxable` instead of `NilRated`, `Exempt`, or `NonGst` | `Invoice.SupplyClassRequired` |
| Regular `NilRated`, `Exempt`, or `NonGst` line carrying a positive tax rate | `Invoice.SupplyClassRateMismatch` |
| Online sale line whose client-supplied HSN/SAC differs from the item/service master | `Sale.HsnCodeMismatch` |
| Online sale submitted against a stale shop tax-profile revision (or omitting revision after GST conversion) | `Sale.TaxProfileChanged` |
| Pre-existing item or service on a converted shop awaiting owner GST approval | `Sale.GstReviewRequired` |
| Line or sale amounts that do not add up | `Invoice.AmountsDoNotReconcile` |
| Taxable and exempt items together for a registered buyer (Rule 46A is for unregistered recipients only) | `Invoice.MixedSupplyToRegisteredBuyer` |
| Goods and services together whose places of supply differ (services for an out-of-state buyer), none stated | `Invoice.PlaceOfSupplyRequired` |
| Sale return on a Regular invoice after 30 November following the invoice's financial year (CGST Section 34(2)) | `GstCreditNote.TimeLimitExpired` |
| Voiding a sale return whose GST credit note belongs to a closed posting period | `GstCreditNote.OriginalPeriodClosed` |
| Voiding a sale return whose GST credit note sits in a filed GST return (GSTR-1 or IFF) | `GstReturn.DocumentInFiledReturn` |

Offline sales already handed over on a device always post; if their profile refuses them they post without a
document and open an informational `DocumentReview` case.

## Credit notes (Section 34)

A Regular seller's sale return that reverses taxable value or output tax on a documented invoice issues one frozen
`IssuedCreditNoteSnapshot` (`version: 1`) on `sale_returns` and projects negative rows into `gst_outward_lines` in the
same transaction. Composition sellers, unregistered sellers, snapshot-less legacy sales, and commercial-only (non-tax)
adjustments do not issue a GST credit note. Each shop configures a distinct `creditNoteSeriesCode` (default `CN`, up to
4 ASCII letters/digits, must differ from `invoiceSeriesCode`); `invoice_sequences` enforces one `DocumentNature`
(`Invoice` or `CreditNote`) per `(shop_id, fiscal_year_start, series_code)`.

| # | Case (seller in Karnataka, 29) | Return | Credit note | Tax components | Note value |
|---|---|---|---|---|---|
| CN-1 | Regular, intrastate full return on ₹100 @ 18% | ₹118 refunded | Credit note (`CN/…`) | CGST 9% ₹9 + SGST 9% ₹9 | ₹118 |
| CN-2 | Regular, interstate B2B (POS 33) full return | ₹118 refunded | Credit note (`CN/…`) | IGST 18% ₹18 | ₹118 |
| CN-3 | Regular, Chandigarh (04) intrastate full return | ₹118 refunded | Credit note (`CN/…`) | CGST 9% ₹9 + UTGST 9% ₹9 | ₹118 |
| CN-4 | Regular, partial return ₹50 on ₹118 (odd paisa) | ₹42.37 taxable + ₹7.63 tax | Credit note (`CN/…`) | CGST ₹3.82 + SGST ₹3.81 | ₹50.00 |
| CN-5 | Regular, mixed invoice-cum-bill (₹100 @ 18% + ₹50 exempt) | ₹168 refunded | Credit note (`CN/…`) | CGST ₹9 + SGST ₹9; ₹50 exempt | ₹168 |
| CN-6 | Regular, refund above paid share (₹150 on ₹118) | ₹100 taxable + ₹18 tax + ₹32 non-tax | Credit note omits ₹32 non-tax | CGST ₹9 + SGST ₹9 | ₹118 |

Voiding a return with a credit note requires both the void month and the credit note's original month to be open and
the credit note's covering outward GST return (`Gstr1`, or `Iff` for a QRMP registered buyer) not to be `Filed`
(`GstReturn.DocumentInFiledReturn`). When allowed, the void marks `credit_note_status = Cancelled` and appends positive
cancellation rows into `gst_outward_lines` in the credit note's original `return_period`.

## Domestic inward documents

| Purchase document | Recorded effect |
|---|---|
| Supplier invoice or debit note | Positive inward tax facts and declared ITC by tax head. |
| Supplier credit note | Negative inward facts against the original invoice. |
| Bill void | Opposite inward amounts in the open void month. The original booking stays in its period. ITC that a filed GSTR-3B already claimed for the bill is taken back in 4B(2) of the return covering the void month. |
| Reverse-charge purchase | Separate GST and cess obligations. Supplier payable covers the goods or services and round-off. |
| Operating or capital expense with GST | Single-rate inward expense with eligibility and category. An expense is always an invoice, so the duplicate check against bills covers only the supplier's invoices; a debit or credit note may reuse the number. |
| Commercial purchase return debit note | Printable shipment snapshot. Accepting the supplier’s credit note records the inward GST adjustment. |

Line eligibility supports eligible ITC, section 17(5) blocks, rule 42/43 reversals and other ineligibility.
Import/SEZ purchases and automatic statutory apportionment are outside this workflow. Review 2 accountant sign-off remains pending.

## Outward documents outside scope

IRN e-invoicing and B2C dynamic QR, exports and SEZ supplies, reverse charge, cess, special valuation,
device-side GST printing, financial credit notes without a return, and outward debit notes. Purchase-side reverse charge is covered above.

## GST returns and Tally scope under accountant review

Review 1 covers invoices, outward returns and initial Tally vouchers. Review 2 covers inward supplies, ITC,
GSTR-3B and the remaining Tally vouchers. Packet R2-2026-12-07 records the approved AI revisions for 20 synthetic cases.
The original draft figures remain reference inputs where the approved worked outcomes differ.

### Filing profile

Review 1 (built).

| Rule | Proposed treatment for review |
|---|---|
| R-PRF-1 | **Built.** Effective-dated `Monthly` / `Quarterly` (QRMP) filing frequency per regular GST shop (`shop_gst_filing_profile_revisions`, append-only). `Quarterly` requires AATO ≤ ₹5 crore; frequency changes take effect on quarter starts (1 Apr / 1 Jul / 1 Oct / 1 Jan), except a newly registered shop's first declaration starting in its registration month. |
| R-PRF-2 | **Built.** Owner self-declares preceding-FY PAN-level aggregate turnover band (`UpToFiveCrore` / `AboveFiveCrore`) per shop; subsequent band changes take effect on 1 April (start of a financial year). Optional `GstRegistrationDate` (≥ 2017-07-01, not in the future) is stored on `Shop`. |
| R-PRF-3 | **Built.** Only Regular GST shops declare a filing profile (Composition and Unregistered shops are refused; Composition shops may still record a GST registration date). Regular shops are not blocked from selling before declaring a filing profile. |

### Supply classification

Review 1 (built).

| Rule | Proposed treatment for review |
|---|---|
| R-CLS-1 | **Built.** Goods (`Item`) and services (`Service`) carry `GstSupplyClass` (`Taxable`, `NilRated`, `Exempt`, `NonGst`; default `Taxable`). Non-taxable classes require a 0% tax rate; Regular shops cannot bill a 0% line as `Taxable`. Catalogue endpoints expose `gstGap` (`MissingHsn`, `ShortHsn`, `ClassRequired`) and `GstGapCounts` for Regular shops. |
| R-CLS-2 | **Built (capture).** From snapshot `version: 3`, every `InvoiceDocumentLine` records `SupplyClass` and `SaleItemId` at issue, and `InvoiceSellerProfile` freezes `TurnoverBand`. Older `version: 1`/`2` snapshots (and null-class 0% Regular lines) continue to deserialize cleanly and flag `InvoiceDocumentLines.NeedsClassReview(...)` for the GSTR-1 return-draft reporting choice in Step 08 without mutating issued invoices. |
| R-CLS-3 | **Built.** Table 8 (`exemp` / `nil.inv`) aggregates nil-rated, exempt and non-GST outward supplies (net of non-taxable credit-note lines) across `INTRB2B`, `INTRAB2B`, `INTRB2C`, and `INTRAB2C`, omitting zero buckets. |
| R-CLS-4 | **Built.** Mixed supplies on an `InvoiceCumBillOfSupply` route taxable lines to B2B/B2CL/B2CS and nil/exempt/non-GST lines to Table 8 (`exemp`) only. The existing registered-buyer mixed-supply refusal is preserved. |

### HSN, SAC and units

Review 1 (HSN/SAC format & AATO length rules built).

| Rule | Proposed treatment for review |
|---|---|
| R-HSN-1 | **Built (stricter product rule).** HSN/SAC values must be 4, 6, or 8 digits everywhere (`HsnCode`). Every Regular-shop line except `NonGst` (both B2B and B2C) requires an HSN/SAC of at least 4 digits (`UpToFiveCrore` or undeclared) or 6 digits (`AboveFiveCrore` or `EInvoiceStatus.Exempt`). Online sales default line HSN from the item/service master and refuse mismatches (`Sale.HsnCodeMismatch`); offline sync keeps the device-printed HSN and records a warning if the master changed. |
| R-HSN-2 | **Built.** Table 12 is split into `hsn_b2b` (registered buyers) and `hsn_b2c` (unregistered buyers), grouped by HSN/SAC, UQC and rate, with credit notes reducing net quantity, taxable value and tax, validated against the vendored GSTN offline-tool JSON schema. |
| R-HSN-3 | **Built.** Goods carry standard GSTN UQCs (`NOS`, etc.); services (SAC `99*` or UQC `NA`) report `uqc = "NA"` and `qty = 0`. |

### Large B2C sales

Review 1.

| Rule | Proposed treatment for review |
|---|---|
| R-B2CL-1 | **Built.** Interstate taxable supply to an unregistered buyer is B2CL when tax-inclusive invoice value is strictly `> ₹2,50,000` before 2024-08-01 and strictly `> ₹1,00,000` on or after 2024-08-01 (Notification 02/2024-CT). Equality stays in B2CS. |
| R-B2CL-2 | **Built.** Credit note against a B2CL invoice reports in CDNUR (`typ: B2CL`); credit note against a B2CS invoice nets into B2CS in the note's reporting month. |

### Credit and debit notes

Review 1.

| Rule | Proposed treatment for review |
|---|---|
| R-CN-1 | **Built.** Regular-seller returns that reverse taxable value or output tax on a documented invoice issue a frozen `IssuedCreditNoteSnapshot`; commercial-only non-tax remainders (e.g. refunds above paid share) are excluded from the credit note. |
| R-CN-2 | **Built.** Separate sequential credit-note series per GSTIN and financial year (`creditNoteSeriesCode`, default `CN`, max 16-char formatted number), tracked by `invoice_sequences.document_nature = 'CreditNote'` and prevented from colliding with invoice series. |
| R-CN-3 | **Built.** Credit note uses the return's shop-local business date as note date and inherits buyer, place of supply, interstate flag, HSN/SAC and UQC from the frozen original invoice snapshot. |
| R-CN-4 | **Built (refusal).** Statutory cutoff per CGST Section 34(2): 30 November following the invoice's financial year (`CreditNoteTimeLimit`). Returns after the deadline are refused with `GstCreditNote.TimeLimitExpired` (carrying `lastIssueDate` and `invoiceFiscalYear` metadata); commercial-only post-deadline override is deferred. |
| R-CN-5 | **Built.** Voiding a return whose credit note belongs to a closed posting period is refused with `GstCreditNote.OriginalPeriodClosed`; if the credit note's covering outward GST return (`Gstr1` or QRMP `Iff`) is `Filed`, voiding is refused with `GstReturn.DocumentInFiledReturn` even after an acknowledged posting-month reopen. When allowed, voiding marks `credit_note_status = Cancelled`, keeps the frozen snapshot intact, and appends positive cancellation rows to `gst_outward_lines` in the note's original `return_period`. |
| R-CN-6 | Defer post-sale discounts without a return and financial credit notes in phase 1. |
| R-CN-7 | **Built.** Label the merchant's spendable balance instrument "store credit voucher" and use "GST credit note" for the statutory document. |
| R-CN-8 | Outward price-increase debit notes are deferred. Goods returned to a supplier are recorded against the supplier bill (review 2) and exported to Tally as a Debit Note voucher (TV-11). |
| R-CN-9 | **Built.** Composition and unregistered sellers issue no GST credit note on returns; returns stay commercial records. |

### Document series

Review 1.

| Rule | Proposed treatment for review |
|---|---|
| R-DOC-1 | **Built.** Reportable outward natures in phase 1: Tax Invoices and Bills of Supply (Table 13 `doc_num: 1` "Invoices for outward supply", one row per distinct series) and Credit Notes (`doc_num: 5`). Unregistered-seller commercial receipts (`R-CN-9`) are excluded. |
| R-DOC-2 | **Built.** Table 13 reports series, nature, `from`, `to`, `totnum`, `cancel`, `net_issue` per period owning the issued/cancelled documents. |
| R-DOC-3 | **Built.** A series row covers only numbers the period accounts for: documents issued in it, plus the unused tail of offline leases that expired in it (the IST month of the expiry instant), counted as `cancel` (e.g., `200 / 163 / 37` when the 37 used numbers sync that month), so no number is reused or reported twice (CGST Rule 46). Other numbers inside the row's span may be in use elsewhere (an open lease, another month), so they raise the `NumberingGaps` warning and are never counted as `cancel`. |
| R-DOC-4 | **Built.** Snapshot-less GST sales (`SnapshotlessSales`) and unprojected GST sales (`UnprojectedSales`) surface as blocking GSTR-1 checklist items and refuse `prepare` (`GstReturn.Gstr1BlockingIssues`) until resolved; draft summary and export remain accessible and identify affected sales. |
| R-DOC-5 | **Built.** Cancelled credit notes are excluded from value tables and counted as `cancel` in their own credit-note series (`doc_num: 5`). |

### Filing and reopening

Review 1.

| Rule | Proposed treatment for review |
|---|---|
| R-PER-1 | **Built (period model & filing lock).** QRMP eligible up to ₹5 Cr AATO; IFF covers months 1 and 2 for B2B and CDNR (does not close the posting month); quarterly GSTR-1 covers all three months (closes open posting months on filing) and excludes registered-buyer rows already reported in a filed IFF. |
| R-PER-2 | **Built (phase 1 terminal filing + acknowledged posting reopen).** A `Filed` GST return is terminal in phase 1 (no un-filing; filed figures JSON and ARN are frozen). Reopening a posting month covered by a filed GST return requires Owner authority plus explicit `acknowledgeFiledReturn: true` (otherwise refused with `GstReturn.PostingMonthFiled`) and appends an immutable `PostingReopenAcknowledged` event on each covering filed return without changing the filed return's status or figures. |
| R-PER-3 | **Built (carry-forward assignment; Section 50 warning in Step 08/12).** Carrying a late-synced invoice (e.g., March invoice synced in April after March GSTR-1 is filed) into the next open period is assigned automatically by the posting fence (`return_period` walks forward past filed returns; a filed quarter jumps to the next quarter's first month) while preserving the original `doc_date`. |
| R-PER-4 | Portal amendments remain manual in phase 1. Confirm the treatment of prior-period corrections and applicable amendment tables. |

### Rounding

Review 1.

| Rule | Proposed treatment for review |
|---|---|
| R-RND-1 | **Approved.** Line taxes round half away from zero to two decimals and freeze at issue; GSTR-1 reports frozen two-decimal sums and surfaces any paise difference against portal per-rate recomputation without silent adjustment. |
| R-RND-2 | **Approved (Review 1 scope; confirm 3B portal entry in Review 2).** GSTR-1 accepts two-decimal paise values; CGST Section 170 applies to final tax/interest/refund payable rounded to the nearest rupee on GSTR-3B payment/offset. |

### Reverse charge

Review 2.

| Rule | Proposed treatment for review |
|---|---|
| R-RCM-1 | Accountant confirms which retail purchase scenarios to show as hints and the applicability dates, including freight, legal/security services, rent and sponsorship. The user flags each applicable bill or expense. |
| R-RCM-2 | Confirm the liability row, cash-payment requirement, ITC eligibility, timing and evidence separately. Show recorded reverse-charge liability even when documentation is incomplete. |
| R-RCM-3 | Phase 1 accepts an externally prepared self-invoice. The owner records its number and date against the purchase. If either required field is missing, identify the bill and missing field in the draft and both Excel and PDF exports. Export remains available and includes the recorded liability. Verify which purchases require a reference. |

### Input tax credit

Review 2.

| Rule | Proposed treatment for review |
|---|---|
| R-ITC-1 | Confirm eligible inputs and capital goods, section 17(5), place-of-supply ineligibility and manual 42/43 reversals. Obtain examples and exact worksheet row mappings. |
| R-ITC-2 | For ordinary domestic purchases, show unmatched ITC as pending. Include an otherwise eligible bill in 4A(5) only once linked to a matching GSTR-2B entry. A user can resolve a real pair. Owner confirmation alone cannot supply a missing entry. Keep RCM under its separate rule. |
| R-ITC-3 | Include a phase 1 report for fully or partially unpaid bills with ITC claimed at 180 days. Show supplier, invoice date, unpaid balance and ITC claimed per bill. Include a paid-in-full control and partial payments in the review. Running the report leaves GSTR-3B unchanged. Accountant confirms the start date, applicability and exceptions. |
| R-ITC-4 | Confirm the statutory claim deadline, earlier applicable cutoffs, and dated exceptions. |

### GSTR-2B matching

Review 2.

| Rule | Proposed treatment for review |
|---|---|
| R-2B-1 | Use supplier GSTIN, financial year and normalized invoice number. Compare numbers in capitals, ignoring spaces and the characters / - \ . _ and dropping leading zeros from each group of digits, so INV/0012 and INV-12 both compare as INV12. Retain original numbers. A collision such as INV/0012 and INV-12 in 2B shows both numbers, marks DuplicateIn2B and leaves the bill unpaired until manual selection, even for identical amounts. |
| R-2B-2 | Default to ₹1.00 inclusive per shop, configurable. Compare taxable value and each tax component independently. Show exact differences within and outside tolerance. ₹1.00 passes and ₹1.01 exceeds tolerance. Record date differences for review. |
| R-2B-3 | Accountant approves outcomes, pairing decisions, ITC amounts and advisory IMS actions for all six cases. Use “no portal action” where no IMS entry exists. The application provides advice only. |

### Inventory cost

Review 2.

| Rule | Proposed treatment for review |
|---|---|
| R-COST-1 | A regular-shop owner can opt in with an effective date. Once active and the supplier bill is recorded, exclude recoverable GST from inventory cost for subsequent sales of the linked goods. Retain frozen costs for earlier sales. Ineligible GST remains in cost. Avoid a second deduction on already tax-exclusive costs. Confirm the treatment for composition and unregistered shops. |

### Tally vouchers

Task 13 exports booked purchases, supplier and customer settlements, expenses, till journals and optional item
vouchers alongside sales and returns. Issued sales and statutory credit notes use their frozen tax component
amounts. The Windows import and GST-classification checks for the new full-export layouts remain part of
native TallyPrime verification.

Review 1 and 2.

| Rule | Proposed treatment for review |
|---|---|
| R-TLY-1 | **Approved (Review 1).** Accounts-only vouchers first; stock-item and batch invoice mode deferred to Step 13+. |
| R-TLY-2 | **Approved.** TV-1 posts a fully paid walk-in cash sale with `Cash` as `PARTYLEDGERNAME` and `ISPARTYLEDGER = Yes`, omitting Sundry Debtor and bill-wise allocation. |
| R-TLY-3 | **Built and verified in TallyPrime Edit Log 7.2 for Review 1 (Sales, Credit Note, Journal); Review 2 pending for Purchase/Debit Note/Receipt/Payment/Contra.** `Journal` is emitted for TV-9 (`SC-` receipt cancellation) and TV-8 (void reversal). Because TallyPrime blocks Cash/Bank ledgers in Journals by default, the TallyPrime company must enable **F12 → Allow Cash Accounts in Journals = Yes** before importing TV-9. |
| R-TLY-4 | **Built (Review 1 ledgers).** Sales (`Sales Accounts`), Cash (`Cash-in-Hand`), UPI/Card (`Bank Accounts`), Customer Receivable / named customers (`Sundry Debtors`), Output CGST/SGST/UTGST/IGST per rate (`Duties & Taxes`), Credit Note Liability / Customer Refunds Clearing (`Current Liabilities`), Sales Return Adjustments (`Indirect Expenses`). |
| R-TLY-5 | **Built.** `New Ref` on debtor credit sales and `Agst Ref` on debtor returns/cancellations, for Sundry Debtors ledgers only (`ISBILLWISEON = Yes`). |

## GSTR-1 table map for review

| Section | Proposed source | Rules |
|---|---|---|
| 4A B2B | Issued taxable lines to registered recipients by invoice and rate | R-HSN-1, R-CLS-4, R-RND-1 |
| 5 B2CL and 7 B2CS | Unregistered sales by place of supply, invoice value and effective threshold | R-B2CL-1, R-B2CL-2 |
| 9B CDNR / CDNUR | GST notes linked to the original invoice and recipient | R-CN-1 through R-CN-5, R-B2CL-2 |
| 8 Nil, exempt and non-GST | Supply class by recipient registration and inter/intrastate status | R-CLS-1 through R-CLS-4 |
| 12 HSN and SAC | Goods or service code, rate, unit and recipient type, net of applicable notes | R-HSN-1 through R-HSN-3 |
| 13 Documents issued | Issued series, cancellations and reconciled offline ranges | R-DOC-1 through R-DOC-5 |
| IFF | Eligible first- and second-month documents, reconciled with quarterly GSTR-1 | R-PRF-1, R-PER-1 |

## GSTR-3B worksheet map for review

| Row | Proposed source or disposition | Rules |
|---|---|---|
| 3.1(a), (c), (e) | Outward taxable net of GST notes, nil/exempt and non-GST amounts respectively | R-CLS-1, R-CN-1, R-RND-1 |
| 3.1(d) | Recorded reverse-charge liability. Show missing required external self-invoice references in both exports. | R-RCM-1 through R-RCM-3 |
| 3.2 | Interstate outward figures split by place of supply and recipient class | R-B2CL-1, R-CLS-1 |
| 4A(3), 4A(5) | Eligible reverse-charge ITC and eligible ordinary domestic purchase ITC respectively | R-RCM-2, R-ITC-1, R-ITC-2 |
| 4B(1), 4B(2), 4C | Permanent and temporary reversals, then net ITC. 4B(2) also takes back credit a filed return claimed for a bill since voided (4B(1) is limited to rules 38, 42, 43 and section 17(5)); it is not reclaimable. Confirm row eligibility and amounts. | R-ITC-1, R-ITC-2 |
| 4D(1), 4D(2) | Confirm treatment of earlier temporary reversals reclaimed and time/POS-ineligible ITC separately. | R-ITC-1, R-ITC-4 |
| 5 | Exempt, composition and non-GST inward by inter/intrastate status | R-ITC-1 |
| 3.1(b), 3.1.1, import/ISD rows, 5.1 and 6.1 | See the scope register for unsupported and portal-completed entries | R-OUT |

## GSTR-2B outcomes and proposed advice

GSTR-2B imports portal JSON and reconciles B2B, B2BA, CDNR and CDNRA against recorded supplier bills.
ISD, ISDA, IMPG and IMPGSEZ are retained for portal totals. The document number comparison ignores case,
common separators and leading zeros within number runs. The default amount tolerance is ₹1 inclusive
per comparable figure. Dates are exact and raw differences remain visible.

Reconciliation and IMS advice are available as separate Excel workbooks. Section 17(5) cases request
manual review for IMS. A GSTIN mismatch remains pending for ITC until the supplier identity is corrected.
Reverse-charge records have no IMS action. The worksheet comparison reads amendment tax deltas from the
portal summary and flags amendment sections with missing or unreadable summary values for review.
The GSTR-3B worksheet and portal submission are outside this reconciliation workflow.

| Outcome | Review action | Worksheet handling |
|---|---|---|
| Matched | Accept if eligible. | Include eligible amount. |
| MatchedWithDifference | Review the discrepancy before acting on IMS. | Hold pending reviewer resolution. |
| OnlyIn2B | Verify against the supplier and purchase evidence. | Hold until a genuine bill is recorded and linked. |
| OnlyInBooks | Follow up with supplier. No IMS entry to act on. | Show pending. |
| DuplicateIn2B | Inspect original numbers and select the genuine entry. | Hold while unpaired. |
| GstinMismatch | Verify supplier identity and the underlying document. | Hold while unresolved. |

## Output formats

| Feature | Decision |
|---|---|
| GSTR-1 | Offline-tool JSON and Excel. The draft shows outstanding issues. |
| GSTR-3B | Excel and PDF worksheets. Both include missing-reference warnings and recorded RCM liability. |
| GSTR-2B | Phase 1 imports portal JSON. Excel import is deferred. Reconciliation and IMS advice export to Excel. |
| Tally | TallyPrime XML masters and vouchers, accounts-only first. |

## R-OUT scope decisions for review

| Review | Subject | Proposed treatment |
|---|---|---|
| 1 | IRN/e-invoicing and dynamic QR | Keep the existing refusal where applicable. |
| 1 | Exports, SEZ and deemed exports | Exclude 6A/6B/6C and proposed 3.1(b) output. |
| 1 | E-commerce operator supplies | Exclude 14/15 and 3.1.1. |
| 1 | Advances | Exclude 11A/11B. Confirm applicability for goods and services. |
| 1 | Portal amendments | Owner completes applicable amendments on the portal. |
| 1 | Cess | Exclude cess-bearing supplies from supported scope. |
| 1 | E-way bills | Outside the supported document set. |
| 1 | Financial credit notes and outward debit notes | Defer statutory export of these documents. |
| 2 | Imports and ISD | Exclude import/ISD credit from supported books calculations. Identify portal-only comparison rows. |
| 2 | TDS and TCS credits | Exclude from worksheets. |
| 2 | GSP/API filing and IMS actions | Export and advisory review only. Merchant makes portal submissions. |
| 2 | Annual return and reconciliation statement | GSTR-9 and 9C outside scope. |
| 2 | Interest, late fee and payment | Complete 3B 5.1 and 6.1 on the portal. |

## Worked examples for returns and Tally

The figures in the linked files are drafts. Each JSON file carries its review number and version. Approval applies only to the reviewed figures and variants.

| Review | ID | Case | Fixture |
|---|---|---|---|
| 1 | G1-B2B-1 | 4A, intrastate one-rate CGST/SGST. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-B2B-1.json) |
| 1 | G1-B2B-2 | 4A, interstate POS 33, two rates and two rows. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-B2B-2.json) |
| 1 | G1-B2B-3 | 4A, Chandigarh intraterritory UTGST in the portal state-tax field. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-B2B-3.json) |
| 1 | G1-B2B-4 | 4A, odd paisa and per-rate reconciliation. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-B2B-4.json) |
| 1 | G1-B2CL-1 | 5, interstate unregistered ₹1,20,000 and threshold/date boundary variants. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-B2CL-1.json) |
| 1 | G1-B2CL-2 | Same invoice value intrastate, expected B2CS. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-B2CL-2.json) |
| 1 | G1-B2CS-1 | 7, counter sales at two rates, POS 29. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-B2CS-1.json) |
| 1 | G1-B2CS-2 | 7, small interstate sale, POS 33 and IGST. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-B2CS-2.json) |
| 1 | G1-B2CS-3 | 7, same-month B2CS credit-note netting. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-B2CS-3.json) |
| 1 | G1-CDNR-1 | 9B, full B2B return in the same month, with composition and not-registered seller variants. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-CDNR-1.json) |
| 1 | G1-CDNR-2 | 9B, partial return against a prior-month invoice. Add a deadline-expired commercial refund variant with unchanged GST. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-CDNR-2.json) |
| 1 | G1-CDNR-3 | 9B, return across two rates. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-CDNR-3.json) |
| 1 | G1-CDNUR-1 | 9B, return against B2CL. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-CDNUR-1.json) |
| 1 | G1-CDNUR-2 | B2CS return allocated to the approved table. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-CDNUR-2.json) |
| 1 | G1-EXEMP-1 | 8, intrastate exempt supply to unregistered buyer, including a 0% line on an older invoice that needs the owner’s class. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-EXEMP-1.json) |
| 1 | G1-EXEMP-2 | 8, interstate nil-rated and non-GST lines to registered buyer. Include the owner’s class choice for 0% lines on older invoices. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-EXEMP-2.json) |
| 1 | G1-EXEMP-3 | Permitted mixed invoice, taxable and exempt parts. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-EXEMP-3.json) |
| 1 | G1-HSN-1 | 12, same HSN and rate on two B2B invoices aggregated. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-HSN-1.json) |
| 1 | G1-HSN-2 | 12, same HSN at two rates on B2C sales, with missing-code and turnover-band digit-count input variants. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-HSN-2.json) |
| 1 | G1-HSN-3 | 12, service SAC and UQC, credit note reduces totals. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-HSN-3.json) |
| 1 | G1-DOC-1 | 13, contiguous online series. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-DOC-1.json) |
| 1 | G1-DOC-2 | 13, reconciled closed lease and proposed 200/163/37 counts. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-DOC-2.json) |
| 1 | G1-DOC-3 | 13, cancelled credit note in its series, including the owner-reopen prerequisite. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-DOC-3.json) |
| 1 | G1-DOC-4 | 13, tax invoice and bill-of-supply series in one month. Include draft/export behavior for a missing required document. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-DOC-4.json) |
| 1 | G1-QRMP-1 | IFF month 1 B2B and quarterly B2CS allocation. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-QRMP-1.json) |
| 1 | G1-PER-1 | Invoice dated 30 March, synced 4 April after March filing. Preserve date, keep March filed and propose next-open-period reporting with “Carried forward from March”. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr1/G1-PER-1.json) |
| 2 | G3-31A-1 | Outward taxable net of notes. Include filed GSTR-3B figures and a revised GSTR-1 comparison with separate reopening. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr3b/G3-31A-1.json) |
| 2 | G3-31C-1 | Nil and exempt outward. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr3b/G3-31C-1.json) |
| 2 | G3-31D-1 | RCM freight liability and external self-invoice reference warnings when applicable. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr3b/G3-31D-1.json) |
| 2 | G3-31E-1 | Non-GST outward. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr3b/G3-31E-1.json) |
| 2 | G3-32-1 | Interstate supplies to unregistered recipients by POS. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr3b/G3-32-1.json) |
| 2 | G3-32-2 | Interstate supplies to composition buyers by POS. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr3b/G3-32-2.json) |
| 2 | G3-4A3-1 | Eligible RCM ITC and approved period. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr3b/G3-4A3-1.json) |
| 2 | G3-4A5-1 | Matched and MatchedWithDifference ordinary purchases. Include ₹1.00/₹1.01 boundary and exact differences. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr3b/G3-4A5-1.json) |
| 2 | G3-4A5-2 | OnlyInBooks, OnlyIn2B, DuplicateIn2B and GstinMismatch. For the ₹1,800 unmatched books example, show ₹1,800 pending and ₹0 in 4A(5). Include genuine manual selection and expected subsequent eligibility. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr3b/G3-4A5-2.json) |
| 2 | G3-4B-1 | Manual 42/43 reversal and its row totals. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr3b/G3-4B-1.json) |
| 2 | G3-4D-1 | Ineligibility and reclaim row mapping as signed for the period. Include 17(5) and verify which rows receive amounts. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr3b/G3-4D-1.json) |
| 2 | G3-5-1 | Exempt and composition inward, split as required. | [JSON](../tests/backend/intelibill/fixtures/gst/gstr3b/G3-5-1.json) |
| 2 | IN-ITC180-1 | Report of bills unpaid 180 days after the invoice date with ITC claimed. Unpaid, part-paid and paid-in-full bills, and the day-180 boundary. | [JSON](../tests/backend/intelibill/fixtures/gst/inward/IN-ITC180-1.json) |
| 2 | IN-COST-1 | Inventory cost without recoverable GST after the owner opts in: earlier sale, later sale, ineligible GST and a cost already recorded without tax. | [JSON](../tests/backend/intelibill/fixtures/gst/inward/IN-COST-1.json) |
| 1 | TV-1 | Fully paid walk-in Sales, Cash as party, CGST/SGST. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-1.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-1.xml) |
| 1 | TV-2 | Named customer sale on account, New Ref. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-2.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-2.xml) |
| 1 | TV-3 | Sale part UPI, part due. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-3.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-3.xml) |
| 1 | TV-4 | Store credit plus cash. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-4.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-4.xml) |
| 1 | TV-5 | Interstate sale with IGST. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-5.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-5.xml) |
| 1 | TV-6 | Credit Note reducing receivable, Agst Ref. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-6.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-6.xml) |
| 1 | TV-7 | Return to store credit and over-refund to Sales Return Adjustments. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-7.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-7.xml) |
| 1 | TV-8 | Journal reversing TV-6 at a later date. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-8.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-8.xml) |
| 1 | TV-9 | SC- receipt cancellation, cash and due. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-9.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-9.xml) |
| 2 | TV-10 | Purchase, intrastate supplier bill with eligible ITC. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-10.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-10.xml) |
| 2 | TV-11 | Debit Note for supplier return. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-11.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-11.xml) |
| 2 | TV-12 | Receipt against TV-2. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-12.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-12.xml) |
| 2 | TV-13 | Payment against TV-10 and expense with GST. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-13.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-13.xml) |
| 2 | TV-14 | Journal for till cash shortage. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-14.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-14.xml) |
| 2 | TV-15 | Contra, ₹5,000 cash deposit from till into mapped bank ledger. | [JSON](../tests/backend/intelibill/fixtures/gst/tally/TV-15.json) · [XML](../tests/backend/intelibill/fixtures/gst/tally/TV-15.xml) |

## Approval

The owner retains the signed email or PDF privately. Record the rule and example IDs actually signed and an opaque evidence reference after each review.

| Review | Scope submitted | Rule and example IDs submitted | Decision | Approval date | Statutory as of | Private reference |
|---|---|---|---|---|---|---|
| 1 | Invoices, outward, initial Tally | R-PRF, CLS, HSN, B2CL, CN, DOC, PER, RND, Review 1 TLY/OUT. Invoice 1–12, all G1, TV-1–9. | Approved (AI statutory & technical review; owner-accepted, not a licensed CA) | 2026-12-06 | 2026-12-06 | AI-REVIEW-1-2026-12-06 |
| 2 | Inward, 3B, remaining Tally | R-RCM, ITC, 2B, COST, applicable TLY/OUT. All G3, IN-ITC180-1, IN-COST-1, TV-10–15. | Approved for implementation by owner-authorized AI review. Native Tally GST classification, repeat-import checks and TV-13/2 GST credit remain open. Formal accountant approval remains open. | 2026-12-07 | 2026-12-07 | AI-REVIEW-2-2026-12-07 |

Portal references for the reviewer. [GSTR-1 portal guide](https://tutorial.gst.gov.in/userguide/returns/Creation_of_Outward_Supplies_Return_in_GSTR-1.htm) · [GST Portal HSN and document-series advisory](https://tutorial.gst.gov.in/downloads/news/updated_advisory_hsn_table12_25042025.pdf) · [GSTR-3B portal guide](https://tutorial.gst.gov.in/userguide/returns/Create_and_Submit_GSTR3B.htm) · [GSTR-2B portal FAQ](https://tutorial.gst.gov.in/userguide/returns/FAQ_gstr2b.htm) · [IMS portal FAQ](https://tutorial.gst.gov.in/userguide/returns/FAQ_IMS_Dashboard.htm)
