import { describe, expect, it } from 'vitest';
import { blankExpenseGst, expenseGstAmounts, expenseGstPayload } from './expense-gst.models';

const draft = () => ({
  ...blankExpenseGst(),
  billNumber: ' BILL-001 ',
  billDate: '2026-12-01',
  supplierId: 'supplier-001',
  supplierName: 'Snapshot name',
  supplierGstin: '29ABCDE1234F1ZS',
  hsnSac: '998313',
  taxableValue: 10.10,
  ratePercent: 5,
  cessRatePercent: 1,
});

describe('expense GST details', () => {
  it('rounds GST and cess separately and excludes both for reverse charge', () => {
    expect(expenseGstAmounts(draft())).toEqual({ taxPaise: 51n, cess: 0.1, total: 10.71 });
    expect(expenseGstAmounts({ ...draft(), reverseCharge: true })).toEqual({ taxPaise: 51n, cess: 0.1, total: 10.1 });
  });

  it('sends only the linked supplier ID and preserves an external self-invoice reference', () => {
    const payload = expenseGstPayload({ ...draft(), reverseCharge: true, externalSelfInvoiceNumber: ' SELF ' });
    expect(payload).toMatchObject({ supplierId: 'supplier-001', billNumber: 'BILL-001', externalSelfInvoiceNumber: 'SELF' });
    expect(payload).not.toHaveProperty('supplierGstin');
    expect(payload).not.toHaveProperty('supplierName');
  });
});
