# Test the GSTR-3B worksheet in local Docker

Start the local stack via `scripts/dev/start-registration-stack.sh` (see
[`docs/licensing-rollout.md`](../../../../docs/licensing-rollout.md)). Use a disposable Regular GST shop for
adjustments and filing checks; recording a filing closes its covered posting months.

## Compare books and GSTR-2B figures

1. Open [Intelibill](http://localhost:4000), sign in as a shop owner, and open **Reports → GST returns → GSTR-3B
   worksheet** ([`/reports/gst/gstr3b`](http://localhost:4000/reports/gst/gstr3b)). Select a financial year and return
   period.
2. Load a statement with one matched ₹100 (+₹9 CGST / ₹9 SGST) bill and one unbooked ₹200 (+₹18 CGST / ₹18 SGST)
   portal-only bill via the [GSTR-2B guide](gstr2b-manual.md). Verify the GSTR-2B source version and reconciliation
   warning appear, row **4A(5)** shows books ₹9 vs comparison ₹27 (−₹18 delta per head), and the portal-only invoice
   remains pending.
3. Select a month with no GSTR-2B import and confirm statement comparison columns show unavailable rather than zero. On
   a QRMP shop, select a quarter and verify the statement period uses the quarter's final month.
4. Download **Excel** and **PDF** and verify period, tax heads, checklist, figures hash, and separate Table 5
   interstate/intrastate rows against the screen.

## Record and reverse an adjustment

1. In an unfiled period, add a **4B(1)** Rule 42 adjustment with CGST ₹1, SGST ₹1, and a test reason: **4B(1)** rises
   by ₹1 per head and **4C** drops by ₹1 per head.
2. Select **Reverse** with a reason: both entries remain in the audit history and net ITC returns to its prior value.
3. On an eligible reverse-charge bill or expense, verify **3.1(d)** reports liability while **4A(3)** starts at zero
   until offset evidence is recorded. Record a **4A(3)** verified offset against that document with a synthetic portal
   reference and verify claims exceeding remaining eligible tax across periods are refused.
4. For unregistered-supplier RCM missing external self-invoice fields, confirm both downloads flag the incomplete bill
   alongside reported liability.

## Check preparation, filing and roles

1. As owner on an ended unfiled period, select **Prepare** to freeze prepared figures and their hash; add an adjustment
   and confirm re-preparation is required before filing.
2. Record external filing on a synthetic test period with a test ARN and valid filing date (after period end, not
   after shop current date): the view and downloads default to the frozen filed snapshot, and GSTR-3B / GSTR-2B writes
   are refused.
3. Verify managers can view, export, and record adjustments while only owners can prepare or record filing; staff,
   Composition shops, and Unregistered shops cannot access the worksheet.

## Backend test commands

```sh
dotnet test --project tests/backend/intelibill/unit/Intelibill.Application.Unit.Tests -- \
  --filter-class '*Gstr3bWorksheetBuilderTests'
dotnet test --project tests/backend/intelibill/integration/Intelibill.Integration.Tests -- \
  --filter-class '*Gstr3bAdjustmentApiTests' --filter-class '*Gstr2bImportTests'
```
