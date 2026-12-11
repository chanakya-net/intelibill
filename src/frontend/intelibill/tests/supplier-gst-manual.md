# Test supplier bills with GST in local Docker

Open [Intelibill](http://localhost:4000) and sign in as an owner. Use a disposable **Regular** GST shop for the basis-switch tests (the supplier-payable switch is permanent for that shop; create another shop to re-test initial defaults). Local registration mail arrives in [Mailpit](http://localhost:8025).

## 1. Record a purchase and check the tax

1. Use a Karnataka shop (state 29) and add an active Regular Karnataka supplier with a valid test GSTIN.
2. Open [Supplier bills](http://localhost:4000/supplier-bills) and choose **Record supplier bill**. Select the supplier, **Invoice**, number **QA/0001**, and today's document date (leave booking date blank).
3. Add one standalone line: description **QA goods**, HSN **1006**, UQC **NOS**, quantity **1**, class **Taxable**, taxable value **100**, purchase GST rate **18**, cess **0**, ITC **Eligible / Inputs**.
4. Enter printed total **118** and round-off **0** (verify preview shows ₹100 taxable, ₹9 CGST, ₹9 SGST, ₹118 total; test **119** for mismatch warning, restore **118**, and save).
5. Attempt another invoice for the same supplier and financial year numbered **qa-1**: expect a normalized duplicate refusal.
6. Test an out-of-state supplier with Karnataka place of supply to verify **₹18 IGST**.
7. On a new reverse-charge bill, enable **Reverse charge applies** with **1% cess** and printed supplier total **₹100**: verify GST **₹18** and cess **₹1** are retained with **₹100** supplier payable, completing any required self-invoice fields.

## 2. Change the source of supplier payables

1. Before switching, receive a **₹118** item from the supplier and confirm the receipt appears under open documents in the supplier payment form (standalone bills in default mode record GST without creating another payable).
2. In **Shop settings → Tills & Expiry → Purchase accounting**, select **Settle supplier bills** and confirm. The earlier receipt remains open for settlement.
3. Receive a new **₹118** item from the supplier: verify it appears under **Goods received awaiting a bill** with zero lot-level outstanding.
4. Record a supplier bill via **Select receipt lots** for that lot (**₹100** taxable, **18% GST**, **₹118** total) and verify the supplier balance posts and links to the receipt.
5. Pay **₹40** allocated to the new supplier bill: verify **₹78** remains outstanding on the bill while the pre-switch receipt stays open.
6. Confirm voiding the allocated bill and correcting its linked receipt cost are both refused.
7. Void a separate unallocated bill with a reason and confirm its lot is released for rebilling (voiding a prior-month bill in the current open month posts a signed reversal in the open period while preserving the prior-period entry).

## 3. Ship a return and accept the supplier's credit

1. On a bill-basis shop, receive two lots from the same supplier and bill each on its own unpaid invoice (**₹100** taxable + **₹18** GST).
2. Create and ship a supplier return across both lots and open **Print debit note**; verify shipment and printing alone do not post GST credit.
3. Accept **₹118** credit per line on the shipped return, entering distinct supplier credit-note numbers and dates for each original invoice, and submit: verify each original invoice's outstanding balance drops once (also test a **₹118.50** bill with **+₹0.50** round-off).

## 4. Record and correct a GST expense

1. In **Expenses**, create a **₹118** operating expense, expand **Add GST bill details**, choose the Regular supplier, enter bill number/date, SAC **998313**, taxable **₹100**, **18%**, **Eligible / Input services**, and save.
2. Reopen and correct the expense in an open period to **₹200** taxable / **₹236** total; verify the adjustment trail and inward-journal reversal + replacement.
3. Confirm recording a supplier bill with the same normalized document number, supplier GSTIN, and financial year is refused, while plain non-GST expenses save normally.

## 5. Verify the inventory cost used by sales

1. Enable **Shop settings → Tills & Expiry → Purchase accounting → Exclude recoverable GST** effective today.
2. Receive **4 units** at **₹472** total tax-included cost and sell 1 unit before billing.
3. Book the supplier bill for all 4 units (**₹400** taxable, **18% GST**, **₹72** eligible ITC, **₹472** total) and sell a 2nd unit; void the unallocated bill and sell a 3rd unit.
4. In **Profit & loss**, verify the three sales retain unit costs of **₹118**, **₹100**, and **₹118**.

## Inspect the inward journal locally

Replace `QA/0001` with your test document number (credit notes and reversals carry signed values):

```sh
docker exec intelibill_postgres psql -U intelibill -d intelibill_dev -c "
  SELECT doc_number, booking_date, return_period, entry_kind,
         taxable_value, igst, cgst, sgst_utgst, cess
  FROM gst_inward_lines
  WHERE doc_number = 'QA/0001'
  ORDER BY booking_date, entry_kind;"
```
