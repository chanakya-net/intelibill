# Test supplier bills with GST in local Docker

Open [Intelibill](http://localhost:4000) and sign in as an owner. Use a disposable **Regular** GST shop for the basis-switch tests. An owner can create another shop to repeat the initial defaults. The supplier-payable switch is permanent for that shop. The app’s local registration email is delivered to [Mailpit](http://localhost:8025).

## 1. Record a purchase and check the tax

1. Use a Karnataka shop (state 29). In **Suppliers**, add an active regular Karnataka supplier with a valid test GSTIN. Select the same shop throughout. If using the prepopulated Docker QA account, use a fresh invoice number such as **QA/0002** and its normalized variant **qa-2** for the duplicate check. Create a fresh shop for the before-switch steps.
2. Open [Supplier bills](http://localhost:4000/supplier-bills) and choose **Record supplier bill**. Select your supplier, **Invoice**, a number such as **QA/0001**, and today’s document date. Leave the booking date blank to book today.
3. Add one standalone line. Enter description **QA goods**, HSN **1006**, UQC **NOS**, quantity **1**, class **Taxable**, taxable value **100**, purchase GST rate **18**, cess **0**, and ITC **Eligible / Inputs**. These are synthetic figures for exercising the calculation.
4. Enter printed total **118** and round-off **0**. Check the preview shows taxable **₹100**, CGST **₹9**, SGST **₹9** and total **₹118**. Enter **₹119** to see the mismatch, restore **₹118**, then record the bill. Open it from the list and check the number, lines and totals.
5. Attempt another invoice for the same supplier in the same financial year using **qa-1**. The duplicate must be refused. Filter the list by supplier and date to check there is one original.
6. For an interstate example, use a supplier registered in a different state and Karnataka as place of supply. The same line should show **₹18 IGST**.
7. For reverse charge, use a fresh document, enable **Reverse charge applies** and enter **1% cess** on the example line. Enter **₹100** as the printed supplier total. The bill retains GST **₹18** and cess **₹1**, with **₹100** payable to the supplier. Complete any self-invoice fields requested for the supplier’s registration type.

## 2. Change the source of supplier payables

1. Before switching, receive a **₹118** item from this supplier through inventory or a purchase order. Open the supplier payment form and locate the receipt under open documents. A standalone bill in this default mode records GST without another payable.
2. In **Shop settings → Tills & Expiry → Purchase accounting**, choose **Settle supplier bills**, read the confirmation and select **Confirm switch**. The old receipt remains a settlement target.
3. Receive a different item from the same supplier for **₹118**. Open the supplier payment form. The new receipt appears in **Goods received awaiting a bill**. Its receipt detail should show zero lot-level outstanding.
4. Open **Supplier bills → Record supplier bill → Select receipt lots**, add that lot and enter a new invoice number. Keep the lot’s full received quantity and unit. Enter **₹100 taxable**, **18% GST**, printed total **₹118**. Save. The bill detail should confirm the supplier balance was posted. The receipt now links to that bill.
5. Pay the supplier **₹40**. Under **Apply payment to documents**, enter **₹40** against the new supplier bill and save. Reopen the form. The bill should show **₹78** outstanding, the old receipt should still be open and the billed lot should no longer contribute to unbilled value.
6. As owner, try to void the allocated bill. The operation must be refused. Try to correct the cost of its linked receipt. The receipt correction must also be refused.
7. On a separate unallocated bill, use **Void bill**, enter a reason and confirm. It should show **Voided** and release its lot for rebilling. For a period-boundary test, use an original prior-month bill and void it in the current open month. In the inward journal the original figures stay in their reporting period and the reversal has the opposite sign in the open period.

## 3. Ship a return and accept the supplier’s credit

1. On a bill-basis shop, receive two lots from the same supplier. Record each on a different invoice. Use one unit at **₹100 taxable + ₹18 GST** for each and leave both unpaid.
2. From the purchase receipt or supplier-return workflow, select the lots, enter quantities and a reason, then ship the goods. Open **Print debit note**. Check the supplier, source invoices, quantities and tax split. Printing and shipment alone must leave the GST credit unposted.
3. Open the shipped return and accept credit. Enter **₹118** against each return line. The form requests a supplier credit note for each original invoice. Give the two notes distinct supplier document numbers, enter each date and inspect the tax values prefilled from the debit note.
4. Submit. Both notes should reference their own invoice and each original invoice’s outstanding balance should fall once. For a rounding case, use one bill at **₹118.50** with **+₹0.50** header round-off and a matching full supplier credit note.

## 4. Record and correct a GST expense

1. Open **Expenses** and create an operating expense (for example, maintenance). Enter total expense **₹118**, paid-to name and date.
2. Expand **Add GST bill details**. Select the regular supplier, enter a new bill number and date, a service description/SAC such as **998313**, taxable value **₹100**, rate **18%**, and **Eligible / Input services**. Confirm the calculated expense is **₹118**, then save.
3. Reopen the expense detail and its correction form. Verify the saved GST information. In an open period, correct the taxable amount to **₹200** and total to **₹236**. Check the replacement expense and the adjustment trail. The inward journal reverses the original and records the corrected values.
4. Attempt to record a supplier invoice using the same normalized expense document number, supplier GSTIN and financial year. Expect a duplicate refusal. For comparison, a plain expense with the GST section left closed should continue to save normally.

## 5. Verify the inventory cost used by sales

1. In the Regular shop, choose **Shop settings → Tills & Expiry → Purchase accounting → Exclude recoverable GST**. Use today as the effective date and confirm.
2. Receive **4 units** of a new item at **₹472 total purchase cost** with **purchase tax included**. Sell one unit before booking the purchase invoice.
3. Record an invoice against the whole original receipt of four units. Enter taxable value **₹400**, **18% GST**, eligible ITC **₹72**, printed total **₹472**. Sell a second unit from the same batch.
4. In **Profit & loss**, compare the two sale lines. The first should retain **₹118** cost. The second should use **₹100**. Void the unallocated purchase invoice and sell a third unit. Its cost should be **₹118** and the first two should still be **₹118** and **₹100**.

## Inspect the inward journal locally

This read-only query shows recent facts across local test shops. Replace the sample document number with your own. Credit notes and reversals use signed values.

```sh
docker exec intelibill_gst09_postgres psql -U intelibill -d intelibill_dev -c "
  SELECT doc_number, booking_date, return_period, entry_kind,
         taxable_value, igst, cgst, sgst_utgst, cess
  FROM gst_inward_lines
  WHERE doc_number = 'QA/0001'
  ORDER BY booking_date, entry_kind;"
```

The local app records purchase evidence. GSTR-2B matching and the GSTR-3B worksheet belong to subsequent GST tasks.
