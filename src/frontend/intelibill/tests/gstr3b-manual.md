# Test the GSTR-3B worksheet in local Docker

Use a disposable shop for changes and for filing tests. Recording a local filing also closes its covered posting months.

## Compare the prepared QA example

1. Open [Intelibill](http://localhost:4000) and sign in as a local owner. The credentials for **GST 10 Local QA**
   are in the worktree's ignored .env.registration/gst10-qa-login.txt file.
2. Open **Reports → GST returns → GSTR-3B worksheet**, or use the [worksheet link](http://localhost:4000/reports/gst/gstr3b).
   Choose financial year **2026–27** and **November 2026**.
3. Check the GSTR-2B source version and reconciliation warning. On the prepared 2B example, row **4A(5)**
   has books CGST and SGST of ₹9 each and comparison CGST and SGST of ₹27 each. The difference is
   −₹18 each. The additional portal-only invoice remains pending. If there is no statement in the QA shop,
   follow the [GSTR-2B guide](gstr2b-manual.md) to load the local November statement first.
4. Pick a month with no import. Statement comparison fields are unavailable. Pick a quarter for a QRMP
   shop and verify the statement period is the quarter's final month.
5. Download **Excel** and **PDF**. Compare the period, tax heads, checklist and figures hash with the
   selected worksheet. Table 5 shows separate interstate and intrastate amounts.

## Record and reverse an adjustment

1. In an unfiled period, add a **4B(1)** Rule 42 adjustment with CGST ₹1, SGST ₹1 and a test reason.
   Only enter synthetic amounts in a disposable shop.
2. The adjustment appears with its actor and reason. **4B(1)** increases ₹1 per head and **4C** decreases
   ₹1 per head. Use **Reverse** and enter a reason. Both entries remain visible, and the net amount
   returns to its starting value.
3. For a booked eligible reverse-charge example, verify **3.1(d)** shows the liability and **4A(3)** starts
   at zero without recorded offset evidence. For **4A(3)**, choose the verified offset basis, select
   the underlying bill or expense, and enter a synthetic portal offset reference. The claim cannot exceed
   eligible tax on that document per head after offsets in all periods. An excessive entry is refused.
4. For unregistered-supplier RCM with an incomplete external self-invoice, verify both downloads show
   the bill and missing fields alongside reported liability.

## Check local preparation, filing and roles

1. As the owner of a **disposable** shop, choose an ended unfiled period. Select **Prepare**.
   Confirm the prepared figures and hash are available. Add an adjustment and verify the new figures
   require preparing again before filing.
2. When the period is ready, use the filing dialog only for a synthetic test period. Enter the test
   ARN and a filing date after the period ends and no later than the shop's current date. The filed
   view and exports default to the frozen snapshot. Adjustment and GSTR-2B write actions are refused.
3. Sign in as a manager to check read, export and adjustment access. The owner alone prepares or
   records filing. A staff account cannot open the worksheet. Composition and unregistered shops
   cannot load a GSTR-3B worksheet.

## Backend test commands

```sh
dotnet test --project tests/backend/intelibill/unit/Intelibill.Application.Unit.Tests -- \
  --filter-class '*Gstr3bWorksheetBuilderTests'
dotnet test --project tests/backend/intelibill/integration/Intelibill.Integration.Tests -- \
  --filter-class '*Gstr3bAdjustmentApiTests' --filter-class '*Gstr2bImportTests'
```
