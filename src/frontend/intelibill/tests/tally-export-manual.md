# Verify the Tally export workspace locally

Open the [local Tally export workspace](http://localhost:4000/reports/tally).

Use a merchant shop with sales, a return, a supplier bill and settlement, a bank
account, and an expense in the same reporting window. Sign in as its owner. Use
a throwaway TallyPrime company with the same name, GST setting and state as the
shop. Enable bill-wise accounting and enable batches and the selected godown
if you will try item invoice mode.

1. Open **Tally export** in the navigation. Open the Sales export menu and confirm
   **Tally export moved** leads to the same page. In Shop settings, check that
   **Open Tally settings** opens the Settings tab for the active shop.
2. In **Settings**, enter the Tally company name exactly as displayed in
   TallyPrime. Save the profile and reload the page. Check that the saved name
   and the selected modes persist. Open the voucher names and verify that clearing
   an override restores the built-in voucher type.
3. In **Ledger mappings**, expand the cash and adjustments groups and check that
   the active bank accounts and expense categories show defaults. Customise an
   applicable role, save the mappings, and reload the page. Use **Reset** to
   restore its default. To check stale edits, edit in two owner tabs and save
   from each. The second tab must show a conflict and let you reload the profile.
4. In **Export**, select the source date range. Download **Masters and vouchers**.
   Open the ZIP if returned. Import the masters file first and then the vouchers
   file. Compare the import results, GST amounts, and bill references and balances
   in TallyPrime to the source documents.
5. Export the same range again with **Send only new and changed vouchers** selected.
   Confirm there are no unchanged vouchers. Remap a ledger used by one voucher,
   correct an exported expense, and export again. Check the altered and cancelled
   counts before importing into TallyPrime. Review any refund clearing entries
   against the actual refund payouts.
6. In **History**, re-download the file and compare it to the original. Use
   **Download full export without tracking** and confirm the export generates a
   file without adding a batch to History. An expired history row has no usable
   download action.
7. Enable **Item invoices** for a copy of the test scenario. Verify stock totals,
   quantities and batch/godown allocations after importing masters first. Add an
   unbilled purchase receipt in the period and check that the export shows a
   supplier bill warning.
8. Download **Opening balances** as of the day before the first voucher period.
   Compare customer and supplier bill-wise balances, counted till cash and stock
   quantities against records on that date. Bank opening balances start at zero.
9. As a manager, confirm profiles and mappings are readable and the export and
   history actions work. As staff, confirm clicking through or navigating directly
   does not open the workspace. Try the export, history table, and settings using
   the keyboard and a 390-pixel mobile viewport.


## Concrete TallyPrime checks

Use a disposable company and keep the TallyPrime release, import settings, counts
and exceptions with the results. In **Alt+O → Import → Configuration**, enable
overwrite for vouchers with the same GUID when testing repeat imports. If the
sample includes a cash journal, enable **Journal → F12 → Allow Cash Accounts in
Journals**. In an existing company, take a backup and review how matching masters
will be updated before you import them. See the
[TallyPrime XML import guide](https://help.tallysolutions.com/import-data-from-xml-or-json/).

For a company that already contains exports from the old Sales menu, test the first
overlapping batch in a restored copy. The new files carry explicit voucher GUIDs,
frozen party ledger names with ID suffixes, and GST identity fields. Compare the
existing party ledgers and bill references before importing an overlapping range
into the original company. The step-02 XML fixtures still work as manual controls
for the earlier layout.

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

For GST, compare the frozen totals to the Intelibill documents and check TallyPrime's
**GSTR-1** and **GSTR-3B** included and uncertain transactions. Keep native classification,
repeat import, Alter, Cancel and item inventory results distinct from Intelibill's XML checks.
