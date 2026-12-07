import { describe, expect, it } from 'vitest';
import { addReceiptLots, billPreviewRequest, newBillEntry } from './supplier-bill-entry';
import type { UnbilledReceiptLot } from '@intelibill/api';

const lot: UnbilledReceiptLot = {
  receiptValueId: 'receipt-1',
  itemId: 'item-1',
  description: 'Tea',
  hsnSac: '0902',
  uqc: 'KGS',
  quantity: 2.5,
  totalCost: 100,
  receiptDate: '2026-12-05',
  purchaseOrderId: null,
  purchaseOrderReceiptId: null,
};

describe('supplier bill entry', () => {
  it('prefills the receipt identity and quantity without applying sale tax or assuming receipt cost is taxable value', () => {
    const entry = addReceiptLots(newBillEntry('supplier-1'), [lot, lot]);
    expect(entry.lines).toHaveLength(1);
    expect(entry.lines[0]).toMatchObject({
      receiptValueId: lot.receiptValueId,
      itemId: lot.itemId,
      hsnSac: lot.hsnSac,
      quantity: 2.5,
      ratePercent: null,
      taxableValue: null,
    });
  });

  it('sends the printed value and external self-invoice fields only when reverse charge is selected', () => {
    const base = addReceiptLots(newBillEntry('supplier-1'), [lot]);
    const entry = {
      ...base,
      supplierDocumentNumber: ' INV/001 ',
      supplierDocumentDate: '2026-12-05',
      documentTotal: 100,
      externalSelfInvoiceNumber: ' SELF/01 ',
      externalSelfInvoiceDate: '2026-12-06',
      lines: base.lines.map((line) => ({ ...line, ratePercent: 5, taxableValue: 100 })),
    };
    expect(billPreviewRequest(entry)).toMatchObject({
      supplierDocumentNumber: 'INV/001',
      documentTotal: 100,
      externalSelfInvoiceNumber: null,
      externalSelfInvoiceDate: null,
    });
    expect(billPreviewRequest({ ...entry, reverseCharge: true })).toMatchObject({
      externalSelfInvoiceNumber: 'SELF/01',
      externalSelfInvoiceDate: '2026-12-06',
    });
    expect(billPreviewRequest({
      ...entry,
      reverseCharge: true,
      externalSelfInvoiceDate: '',
    })).toMatchObject({
      externalSelfInvoiceNumber: 'SELF/01',
      externalSelfInvoiceDate: null,
    });
  });

  it('requires an explicit purchase rate and document total before asking for a server preview', () => {
    const entry = addReceiptLots(newBillEntry('supplier-1'), [lot]);
    expect(billPreviewRequest(entry)).toBeNull();
  });
});
