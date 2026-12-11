# GST Invoice Capability Matrix

Statutory GST documents, return mappings and refusals enforced by the merchant app. Operational period controls and
workflows live in [merchant-feature-rules.md](merchant-feature-rules.md); worked golden fixtures live under
`tests/backend/intelibill/fixtures/gst/`.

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
overseas supplier uses foreign-country code `96`. Format and checksum are validated locally.

Customer profiles record Regular, Composition, SEZ, Unregistered or UIN holder. A customer without an explicit choice
is treated as Regular when a GSTIN is present and Unregistered when blank. UIN validation checks a 15-character
identifier with a GST state prefix; UIN-bearing outward invoices and UIN-specific return tables are not issued yet.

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
`IssuedCreditNoteSnapshot` (`version: 1`) using the return's shop-local business date and inheriting buyer, place of
supply, interstate status, HSN/SAC and UQC from the frozen original invoice snapshot. Composition sellers, unregistered
sellers, snapshot-less legacy sales, and commercial-only (non-tax) remainders do not issue a GST credit note. Under
CGST Section 34(2), returns after 30 November following the end of the original invoice's financial year are refused
(`GstCreditNote.TimeLimitExpired`).

| # | Case (seller in Karnataka, 29) | Return | Credit note | Tax components | Note value |
|---|---|---|---|---|---|
| CN-1 | Regular, intrastate full return on ₹100 @ 18% | ₹118 refunded | Credit note (`CN/…`) | CGST 9% ₹9 + SGST 9% ₹9 | ₹118 |
| CN-2 | Regular, interstate B2B (POS 33) full return | ₹118 refunded | Credit note (`CN/…`) | IGST 18% ₹18 | ₹118 |
| CN-3 | Regular, Chandigarh (04) intrastate full return | ₹118 refunded | Credit note (`CN/…`) | CGST 9% ₹9 + UTGST 9% ₹9 | ₹118 |
| CN-4 | Regular, partial return ₹50 on ₹118 (odd paisa) | ₹42.37 taxable + ₹7.63 tax | Credit note (`CN/…`) | CGST ₹3.82 + SGST ₹3.81 | ₹50.00 |
| CN-5 | Regular, mixed invoice-cum-bill (₹100 @ 18% + ₹50 exempt) | ₹168 refunded | Credit note (`CN/…`) | CGST ₹9 + SGST ₹9; ₹50 exempt | ₹168 |
| CN-6 | Regular, refund above paid share (₹150 on ₹118) | ₹100 taxable + ₹18 tax + ₹32 non-tax | Credit note omits ₹32 non-tax | CGST ₹9 + SGST ₹9 | ₹118 |

## Domestic inward documents

| Purchase document | Recorded effect |
|---|---|
| Supplier invoice or debit note | Positive inward tax facts and declared ITC by tax head. |
| Supplier credit note | Negative inward facts against the original invoice. |
| Bill void | Opposite inward amounts in the open void month. The original booking stays in its period. ITC that a filed GSTR-3B already claimed for the bill is taken back in 4B(2) of the return covering the void month. |
| Reverse-charge purchase | Separate GST and cess obligations. Supplier payable covers the goods or services and round-off; missing external self-invoice number or date surfaces as a warning on the draft and exports while keeping the liability visible. |
| Operating or capital expense with GST | Single-rate inward expense with eligibility and category. An expense is always an invoice, so the duplicate check against bills covers only the supplier's invoices; a debit or credit note may reuse the number. |
| Commercial purchase return debit note | Printable shipment snapshot. Accepting the supplier's credit note records the inward GST adjustment. |

Line eligibility tracks eligible ITC, section 17(5) blocked credits, rule 42/43 reversals, and time or
place-of-supply ineligibility. A standalone 180-day unpaid-bill report surfaces supplier bills (unpaid or partially
paid 180 days after invoice date) with claimed ITC without altering GSTR-3B figures.

## Statutory classification, threshold and rounding rules

- **Supply classes and mixed invoices:** Items and services carry `GstSupplyClass` (`Taxable`, `NilRated`, `Exempt`,
  `NonGst`). Non-taxable classes require a 0% rate, and Regular shops cannot bill a 0% line as `Taxable` (legacy
  pre-v3 0% lines without a class flag `NeedsClassReview` for GSTR-1 without mutating issued invoices). An
  `InvoiceCumBillOfSupply` (unregistered buyers only, Rule 46A) splits taxable lines into B2B/B2CL/B2CS and
  nil/exempt/non-GST lines into Table 8 (`INTRB2B`, `INTRAB2B`, `INTRB2C`, `INTRAB2C`, omitting zero buckets).
- **HSN/SAC and Table 12:** Regular lines (except `NonGst`) require 4/6/8-digit HSN/SAC codes (at least 6 digits when
  AATO > ₹5 Cr or e-invoice exempt). Table 12 splits `hsn_b2b` (registered recipients) and `hsn_b2c` (unregistered
  recipients), grouped by `(HSN/SAC, UQC, rate)` net of credit notes; services (`99*` or `NA`) report `uqc = "NA"` and
  `qty = 0`.
- **B2CL threshold and netting:** An interstate taxable invoice to an unregistered buyer is B2CL (Table 5) when its
  tax-inclusive value is strictly `> ₹2,50,000` before `2024-08-01` and strictly `> ₹1,00,000` on or after `2024-08-01`
  (Notification 02/2024-CT); exact threshold values stay in B2CS (Table 7). Credit notes against B2CL invoices report
  in CDNUR (`typ: B2CL`); credit notes against B2CS invoices net into B2CS in the note's reporting period.
- **Document series (Table 13):** Reports outward Tax Invoices / Bills of Supply (`doc_num: 1`, one row per series) and
  GST Credit Notes (`doc_num: 5`), excluding unregistered receipts. Each series span covers documents issued in the
  period plus the unused tail of offline leases expiring in that IST month (counted as `cancel`, CGST Rule 46); numbers
  held by open leases or other months raise `NumberingGaps` and are never counted as `cancel`. Cancelled credit notes
  are excluded from value tables and counted as `cancel` in `doc_num: 5`.
- **Line rounding vs Section 170:** Line taxes round half away from zero to two decimals and freeze at issue. GSTR-1
  reports frozen two-decimal sums and surfaces any paise difference against portal per-rate recomputation without
  silent adjustment; CGST Section 170 nearest-rupee rounding applies at GSTR-3B final tax/interest/refund payment or
  offset.

## GSTR-1 and IFF section map

| Section | Source |
|---|---|
| 4A B2B | Issued taxable lines to registered recipients by invoice and rate |
| 5 B2CL and 7 B2CS | Unregistered taxable sales split by interstate status, invoice value and the `2024-08-01` B2CL threshold (net of B2CS credit notes) |
| 9B CDNR / CDNUR | Statutory GST credit notes linked to registered invoices (`CDNR`) or B2CL invoices (`CDNUR`, `typ: B2CL`) |
| 8 Nil, exempt and non-GST | Non-taxable lines (net of non-taxable credit-note lines) by recipient registration and inter/intrastate status |
| 12 HSN and SAC | `hsn_b2b` and `hsn_b2c` summaries by code, UQC and rate, net of credit notes |
| 13 Documents issued | Outward invoice (`doc_num: 1`) and credit-note (`doc_num: 5`) series, cancellations and expired offline lease tails |
| IFF | QRMP month-1 and month-2 registered-buyer (`B2B` / `CDNR`) documents, excluded from the covering quarterly GSTR-1 once filed |

## GSTR-3B worksheet map

| Row | Source or treatment |
|---|---|
| 3.1(a), (c), (e) | Outward taxable supplies net of GST credit notes, nil/exempt supplies, and non-GST outward supplies |
| 3.1(d) | Recorded inward reverse-charge liability (missing external self-invoice references are flagged in draft, Excel and PDF) |
| 3.2 | Interstate outward supplies to unregistered persons and composition taxpayers split by place of supply |
| 4A(3) | Eligible reverse-charge ITC claimed against a recorded GST portal offset reference |
| 4A(5) | Eligible ordinary domestic purchase ITC once linked to a reconciled GSTR-2B entry (unlinked books ITC stays pending) |
| 4B(1), 4B(2), 4C | Permanent reversals (section 17(5), rules 38/42/43) in 4B(1); other reversals in 4B(2), including non-reclaimable clawback of ITC claimed in a filed return for a subsequently voided bill; net ITC in 4C |
| 4D(1), 4D(2) | Reclaimed earlier temporary reversals and time- or place-of-supply-ineligible ITC disclosures |
| 5 | Exempt, composition and non-GST inward supplies split by inter/intrastate status |

## GSTR-2B reconciliation rules and outcomes

GSTR-2B imports closed-month portal JSON and reconciles `B2B`, `B2BA`, `CDNR` and `CDNRA` against recorded supplier
bills (`ISD`, `ISDA`, `IMPG` and `IMPGSEZ` are retained for portal totals, and amendment tax deltas are read from the
portal summary). Matching uses supplier GSTIN, financial year and normalized document number: uppercase, stripping
spaces and `/ - \ . _`, and dropping leading zeros from each digit run (`INV/0012` and `INV-12` both normalize to
`INV12`, while original numbers are retained; a normalization collision within 2B marks `DuplicateIn2B` and stays
unpaired until manual selection). Amount comparison defaults to `₹1.00` inclusive per shop (configurable) independently
across taxable value and each tax head (`₹1.00` passes, `₹1.01` exceeds tolerance); date differences are recorded for
review.

| Outcome | Review action | GSTR-3B worksheet handling |
|---|---|---|
| `Matched` | Accept if eligible. | Include eligible amount in 4A(5). |
| `MatchedWithDifference` | Review discrepancy before acting on IMS. | Hold pending reviewer resolution. |
| `OnlyIn2B` | Verify against supplier and purchase evidence. | Hold until a genuine bill is recorded and linked. |
| `OnlyInBooks` | Follow up with supplier (no IMS entry exists). | Show pending; excluded from 4A(5). |
| `DuplicateIn2B` | Inspect original numbers and select the genuine entry. | Hold while unpaired. |
| `GstinMismatch` | Verify supplier identity and underlying document. | Hold until supplier identity is corrected. |

## Outside scope

- IRN e-invoicing and B2C dynamic QR codes
- Exports, SEZ supplies and deemed exports (GSTR-1 6A/6B/6C, GSTR-3B 3.1(b))
- E-commerce operator supplies (GSTR-1 Table 14/15, GSTR-3B 3.1.1)
- Tax on advances and advance adjustments (GSTR-1 11A/11B)
- Outward cess, outward reverse charge, special valuation rules, and e-way bills
- Post-sale financial credit notes without a return, outward debit notes, and device-side offline GST document generation
- Import of goods/services, SEZ purchases, ISD credit, TDS/TCS credits, and automatic rule 42/43 statutory apportionment
- Portal amendment tables, direct GSP/API return filing, live portal IMS submission, GSTR-9 / 9C, and GSTR-3B 5.1 interest/late fee or 6.1 tax payment offset (completed on the GST portal)

Worked JSON and Tally XML golden fixtures for GSTR-1, GSTR-3B, inward ITC/cost, and Tally vouchers live in
`tests/backend/intelibill/fixtures/gst/`.
