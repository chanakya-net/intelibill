import { describe, expect, it } from 'vitest';
import type { SupplierReturnDebitNoteLine, SupplierReturnDetail, SupplierReturnLine } from './supplier-return.models';
import { completeCreditNotes, creditGroupTotal, creditGroups } from './supplier-return-credit-notes';

function line(returnLineId: string, currentOriginalBillId?: string): SupplierReturnLine {
  return {
    returnLineId, currentOriginalBillId, receiptValueId: returnLineId, inventoryBatchId: 'batch', itemId: 'item',
    purchaseOrderReceiptLineId: null, quantity: 1, proposedCreditAmount: 105, receivedQuantity: 2,
    effectiveTotalCost: 210, itemName: 'Tea', uqc: 'KGS', sourceReference: null, stockTransactionId: 'transaction',
    acceptedAmount: null, supplierLedgerEntryId: null,
  };
}

function setup(): SupplierReturnDetail {
  return {
    returnId: 'return', supplierId: 'supplier', returnNumber: 'RTN-1', status: 'PendingSupplierCredit',
    version: 1, reason: 'Returned', shippedAt: '2026-12-07T06:00:00Z', businessDate: '2026-12-07',
    businessTimeZoneId: 'Asia/Kolkata', shopName: 'Retail shop', supplierName: 'Supplier', credit: null,
    lines: [line('r1', 'bill-1'), line('r2'), line('r3', 'bill-2'), line('r4', 'bill-1')],
  };
}

describe('supplier return credit note groups', () => {
  it('prefills only matching frozen lines and compares accepted credit with GST, cess, and round-off', () => {
    const detail = setup();
    const snapshot: SupplierReturnDebitNoteLine = {
      returnLineId: 'r1', receiptValueId: 'r1', description: 'Tea', hsnSac: '0902', uqc: 'KGS', quantity: 1,
      originalBillId: 'bill-1', originalDocumentNumber: 'INV1', originalDocumentDate: '2026-12-05',
      taxableValue: 100, ratePercent: 5, cessRatePercent: 1, igst: 0, cgst: 2.5, sgstUtgst: 2.5, cess: 1,
      total: 106, reverseCharge: false,
    };
    detail.debitNote = {
      number: 'DN1', businessDate: detail.businessDate,
      shopName: 'Shop', shopGstin: null, shopStateCode: '29',
      supplierName: 'Supplier', supplierGstin: null, supplierStateCode: '29', reason: detail.reason, total: 106,
      lines: [snapshot, { ...snapshot, returnLineId: 'r3' }],
    };
    detail.lines = detail.lines.filter((item) => item.returnLineId !== 'r4');
    const groups = creditGroups(detail, []);
    expect(groups[0].input.lines[0]).toEqual({ returnLineId: 'r1', taxableValue: 100, taxOverride: 5, cess: 1 });
    expect(groups[1].input.lines[0]).toEqual({ returnLineId: 'r3', taxableValue: null });
    const rounded = { ...groups[0], input: { ...groups[0].input, roundOff: -0.05 } };
    expect(creditGroupTotal(rounded, { r1: 105.95 })).toEqual({ expected: 105.95, matches: true });
    expect(creditGroupTotal(rounded, { r1: 106 })).toEqual({ expected: 105.95, matches: false });
  });

  it('requires one note for each currently billed group and omits unbilled lines', () => {
    const detail = setup();
    const groups = creditGroups(detail, []);
    expect(groups.map((row) => [row.billId, row.input.lines.map((item) => item.returnLineId)]))
      .toEqual([['bill-1', ['r1', 'r4']], ['bill-2', ['r3']]]);
    expect(completeCreditNotes(groups)).toBe(false);
    const complete = groups.map(({ input }) => ({
      ...input, supplierDocumentNumber: 'CN-' + input.originalBillId, supplierDocumentDate: '2026-12-07',
      lines: input.lines.map((item) => ({ ...item, taxableValue: 100 })),
    }));
    expect(completeCreditNotes(creditGroups(detail, complete))).toBe(true);
  });
});
