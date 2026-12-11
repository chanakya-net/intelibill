# Test GSTR-2B reconciliation in local Docker

Start the local stack via `scripts/dev/start-registration-stack.sh` (see [`docs/licensing-rollout.md`](../../../../docs/licensing-rollout.md)), open [Intelibill](http://localhost:4000), and sign in as an owner or manager of a disposable shop with a Regular GST registration. Open **Reports → GST returns → GSTR-2B reconciliation** ([`/reports/gst/gstr2b`](http://localhost:4000/reports/gst/gstr2b)) and select a completed month with an unfiled GSTR-3B.

## 1. Import a statement and check matching

1. Add an active Regular supplier in the shop's state and record a ₹118 purchase invoice (₹100 taxable at 18% GST) with its booking date in or before the selected open month.
2. Download a statement JSON from the GST portal or build a synthetic fixture from the template below, substituting the shop's GSTIN in `gstin`, the supplier's GSTIN in `ctin`, and the selected month's `MMYYYY` in `rtnprd`.
3. In **Import**, select the JSON file and choose **Import statement**; confirm **Matched** under **Matches** and verify the version and portal-versus-books totals in **Summary**.
4. Re-upload the identical file (version stays unchanged), edit `val` and a line taxable/tax amount to create a second current version while keeping history, then re-upload the first file to create a third version restoring initial totals.
5. Change `gstin` to another test GSTIN or pick a UI month differing from `rtnprd`: expect a validation refusal and unchanged version list.
6. Add a populated unsupported document section (such as `ecom`) to a copy of the JSON: expect a refusal with the previous version left current.

Synthetic Karnataka intrastate fixture (adapt `pos` and IGST/CGST/SGST fields for other states):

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

## 2. Work cases and rematch

1. Add a second unbooked invoice to the JSON, re-import, filter **Cases** by **Only in GSTR-2B**, and open the case.
2. Choose **Flag supplier** with a reason (case stays open with an audit event); on another open case choose **Defer** (records next month and closes the case).
3. On a separate portal-only case, choose **Book new bill**, save the prefilled supplier bill, and return to confirm the linked bill, resolution, and audit event.
4. On a numerical-difference case, compare the exact delta and use **Link to bill** to record review; verify a supplier GSTIN mismatch stays pending for ITC even when linked.
5. Choose **Mark ineligible → Section 17(5)** on an open case, then import a revised statement fixing the amount: the ineligibility decision must persist for the month and appear as manual review in the IMS workbook.
6. Book or void an eligible supplier bill for the month, reopen **Summary** for the books-changed notice, select **Rematch**, and confirm matches and cases refresh.
7. Edit only the `period` query parameter in an open case URL to another month: case details and actions must stay hidden.

## 3. Export and verify access

1. From **Summary**, download the reconciliation workbook and IMS advice workbook and verify **Summary**, **Matches**, **Cases**, **Other portal documents**, and **IMS advice** sheets against the UI.
2. Sign in as `Staff`: reconciliation navigation is hidden and direct navigation is denied.
3. Once a period's GSTR-3B is filed, import, rematch, and case mutations return `GstReturn.AlreadyFiled` while historical imports and workbooks remain readable.

Focused backend integration checks:

```sh
dotnet test --project tests/backend/intelibill/integration/Intelibill.Integration.Tests -- \
  --filter-class '*Gstr2bImportTests' --filter-class '*Gstr2bItcReadModelTests'
```
