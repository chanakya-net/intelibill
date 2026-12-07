# Test GSTR-2B reconciliation in local Docker

Open [Intelibill](http://localhost:4000) and sign in as an owner or manager of a shop with a Regular GST registration.
Choose **Reports → GST returns → GSTR-2B reconciliation**, or open the [reconciliation page](http://localhost:4000/reports/gst/gstr2b).
Select a completed month with an unfiled GSTR-3B. Use a disposable shop and synthetic records to exercise re-import or filing behavior.

## 1. Import a statement and check matching

1. For the prepared local example, use **GST 10 Local QA**, select **November 2026**, and open **Summary**.
   The supplied test file is `.env.registration/gstr2b-qa-november-2026.json` relative to the worktree, and the
   local credentials are in `.env.registration/gst10-qa-login.txt`. Expect one match and one case where the document exists only in GSTR-2B. The matched bill has ₹100 taxable value, ₹9 CGST and ₹9 SGST. The missing bill adds ₹200 taxable, ₹18 CGST and ₹18 SGST to the portal side.
2. To create a new example, add an active Regular supplier in the shop's state. Record a ₹118 purchase invoice with a ₹100 taxable line at 18% GST, and note its printed number, GSTIN and date. The booking date must be in the selected month or earlier, and the financial posting month must be open.
3. Download the completed statement's JSON from the GST portal, or create a local synthetic JSON using the example below. Use the shop's GSTIN in `gstin`, the supplier's GSTIN in `ctin`, and the selected month's `MMYYYY` in `rtnprd`.
4. In **Import**, choose the JSON file and select **Import statement**. In **Matches**, confirm the uploaded and booked invoice show **Matched**. Check the version and portal-versus-books totals in **Summary**.
5. Re-upload the same bytes. Version stays the same. Change the test file's `val` and an item tax or taxable amount, then upload it. A second version becomes current and the old version stays listed. Upload the first file again to create another version and restore its results.
6. Change only the recipient GSTIN to a different valid test GSTIN, or choose another month while retaining the file's original month. Expect a validation message and an unchanged version list.
7. Add a populated unsupported document section such as `ecom` to a copy of the fixture. Expect the upload
   to be refused and the previous version to stay current.

For a local fixture, replace the two GSTIN placeholders with values from the disposable shop and supplier. Use the same invoice number, date and amounts for the bill:

```json
{
  "data": {
    "gstin": "YOUR_SHOP_GSTIN",
    "rtnprd": "112026",
    "version": "1.0",
    "gendt": "04-12-2026",
    "docdata": {
      "b2b": [{
        "ctin": "YOUR_SUPPLIER_GSTIN",
        "inv": [{
          "inum": "QA-2B/001",
          "dt": "18-11-2026",
          "typ": "R",
          "pos": "29",
          "val": 118,
          "rev": "N",
          "itcavl": "Y",
          "items": [{ "num": 1, "rt": 18, "txval": 100, "camt": 9, "samt": 9 }]
        }]
      }]
    }
  }
}
```

The example uses Karnataka for both sides. For another state, adapt the state code and tax split to the test bill.

## 2. Work cases and rematch

1. Add another invoice to the JSON with a different number and keep it out of the books. Import the updated file. Open **Cases**, filter for **Only in GSTR-2B**, and open its case.
2. Choose **Flag supplier**, enter a reason, and confirm. The case stays open and shows one audit event. Try **Defer** on an open case and verify that the next month is recorded and the case closes.
3. In a separate case use **Book new bill** to open a prefilled supplier bill. Review the source date and booking date, enter the item or service details and save. Return to the case and confirm the link. Check the linked bill, case resolution and audit event.
4. For a case with a numerical difference, open both sides and compare the exact delta. **Link to bill** records an explicit review of the existing pair. A supplier GSTIN mismatch stays pending for ITC even after a link.
5. For a separate eligible-looking case, choose **Mark ineligible → Section 17(5)**. Import a revised statement that fixes the amount. The case must retain the ineligibility decision for the month and show manual review in the IMS workbook.
6. Add or void a supplier bill eligible for this month and reopen **Summary**. Check the books-changed notice, select **Rematch**, and verify the matches and cases refresh.
7. After returning from the supplier bill form, change only the `period` parameter in the case URL to a
   different month. The case details should be unavailable and its actions should be hidden.

## 3. Export and verify access

1. In **Summary**, download the reconciliation workbook and the IMS advice workbook. In Excel or LibreOffice, open **Summary**, **Matches**, **Cases**, **Other portal documents**, and **IMS advice** in the reconciliation file. Open **IMS advice** in the separate file. Check document numbers, amounts and review suggestions against the app.
2. Sign in as staff in a disposable shop. The reconciliation navigation is hidden and the route denies access.
3. For a pre-seeded filed GSTR-3B integration fixture, import, rematch and case writes return `GstReturn.AlreadyFiled`. Previous imports and reports remain readable. The local app can exercise this refusal through the backend integration test before the production GSTR-3B worksheet is implemented.

To rebuild the prepared registration stack from this worktree:

```sh
COMPOSE_PROJECT_NAME=intelibill-gst09 INTELIBILL_CONTAINER_PREFIX=intelibill_gst09 \
  scripts/dev/start-registration-stack.sh build merchant-migrate backend frontend
COMPOSE_PROJECT_NAME=intelibill-gst09 INTELIBILL_CONTAINER_PREFIX=intelibill_gst09 \
  scripts/dev/start-registration-stack.sh up -d --no-build --wait frontend
curl -f http://localhost:5277/health/ready
```

To run the focused backend checks from the worktree:

```sh
dotnet test --project tests/backend/intelibill/integration/Intelibill.Integration.Tests -- \
  --filter-class '*Gstr2bImportTests' --filter-class '*Gstr2bItcReadModelTests'
```
