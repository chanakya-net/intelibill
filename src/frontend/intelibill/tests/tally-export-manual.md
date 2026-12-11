# Verify the Tally export workspace locally

Open the [local Tally export workspace](http://localhost:4000/reports/tally) as the owner of a shop containing sales, a
return, a supplier bill and settlement, a bank account, and an expense in the reporting window. Pair it with a
disposable TallyPrime company matching the shop's name, GST setting, and state (enable bill-wise accounting, plus
batches and the selected godown when testing item invoices).

1. Confirm navigation opens **Tally export**, the Sales export menu links to the workspace, and **Open Tally settings**
   in Shop settings opens the **Settings** tab.
2. In **Settings**, save the exact TallyPrime company name and modes, reload to confirm persistence, and clear a
   voucher-name override to verify the built-in default returns.
3. In **Ledger mappings**, inspect bank and expense-category defaults, save a custom mapping, test **Reset**, and save
   from two concurrent owner tabs to verify optimistic-concurrency conflict handling.
4. In **Export**, download **Masters and vouchers** for the date range, import masters before vouchers in TallyPrime,
   and compare GST totals, bill references, and party balances against Intelibill.
5. Re-export with **Send only new and changed vouchers** (expect zero unchanged vouchers), then remap a used ledger and
   correct an exported expense to verify altered and cancelled voucher counts.
6. In **History**, re-download the batch and compare bytes; verify **Download full export without tracking** produces a
   file without adding a history row and expired batches disable download.
7. Enable **Item invoices** to verify stock quantities and batch/godown allocations after importing masters, and add an
   unbilled purchase receipt to confirm the unbilled-stock warning appears.
8. Download **Opening balances** as of the day before the first voucher period and verify party bill-wise balances,
   counted till cash, zero bank openings, and stock quantities.
9. Verify managers have read/export/history access while staff are denied, and exercise keyboard navigation and a
   `390px` mobile viewport.

## Concrete TallyPrime checks

In TallyPrime (**Alt+O → Import → Configuration**), enable overwrite for vouchers with the same GUID when testing
repeat imports, and enable **Journal → F12 → Allow Cash Accounts in Journals** when testing cash variance journals. See
the [TallyPrime XML import guide](https://help.tallysolutions.com/import-data-from-xml-or-json/). When testing a
company that previously imported legacy Sales-menu exports, validate the first overlapping batch in a backup copy first
(exports carry explicit voucher GUIDs, ID-suffixed frozen party ledger names, and GST identity fields).

| Test case | Expected result |
|---|---|
| ₹100 taxable walk-in sale with ₹9 CGST and ₹9 SGST | Sales ₹100, each output tax ledger ₹9, and ₹118 Cash debit. No walk-in receivable under the default Cash setting. |
| ₹118 named customer credit sale, then payment allocated to it | The sale opens a ₹118 New Ref and the receipt clears the same number with Agst Ref. GST remains on the sale. |
| Supplier bill ₹11,800 with ₹900 CGST and ₹900 SGST, accepted supplier credit ₹2,360, then payment ₹9,440 | The bill opens ₹11,800, the debit note reduces that reference, and the payment closes it. Only one Payment records the ₹9,440 settlement. |
| Cash expense followed by a correction | First export has a Payment. Next Only new export contains one Cancel with the original REMOTEID and one Create for the replacement. Export once more and confirm both are absent. |
| Remap the sales ledger after a first import | Only new produces an Alter for the affected sale and includes its new ledger master when using All. Check Day Book and ledger balances for a single sale after import. |
| Cash moved to a mapped bank, or a shortage on till close | Confirm Contra for the cash-to-bank movement and Journal for the variance. Compare Cash and the counter ledger. |
| Stand-alone store-credit void without refund evidence | The Journal debits Credit Note Liability and credits Store Credit Void Clearing. |
| Billed batch of 10 units, sale of 2 and stock loss of 1 | Item mode reports 7 units in the godown when the opening stock is zero. Compare Stock Summary and batch detail. |
| Opening balances at the prior day | Match each party and open bill to Intelibill at close of business. Treat Cash as the sum of latest counted till closes through that date and bank openings as zero. |

Compare frozen GST totals against Intelibill documents and review TallyPrime's **GSTR-1** and **GSTR-3B** included and
uncertain transactions separately from XML schema checks.
