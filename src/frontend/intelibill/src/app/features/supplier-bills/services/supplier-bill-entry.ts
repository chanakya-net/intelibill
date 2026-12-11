import type {
  SupplierBillPreviewRequest,
  SupplierBillRequestLine,
  UnbilledReceiptLot,
} from '@intelibill/api';

import { isWellFormedHsnCode } from '../../../shared/gst/gst-supply-class';
import { QUANTITY_UNITS } from '../../../shared/quantity/quantity-units';

export const SUPPLIER_BILL_DOCUMENT_TYPES = ['Invoice', 'DebitNote', 'CreditNote'] as const;
export const SUPPLIER_BILL_STATUSES = ['Recorded', 'Voided'] as const;
export const SUPPLIER_BILL_ITC_ELIGIBILITY = ['Eligible', 'Ineligible17_5', 'ReversalRule42_43', 'IneligibleOther'] as const;
export const SUPPLIER_BILL_ITC_NATURE = ['Inputs', 'InputServices', 'CapitalGoods'] as const;
export const SUPPLIER_BILL_UQC = [...QUANTITY_UNITS.map((unit) => unit.documentUnit), 'OTH', 'NA'];
export const SUPPLIER_BILL_LINE_LIMIT = 200;

export type BillEntryLine = Omit<SupplierBillRequestLine, 'quantity' | 'taxableValue' | 'ratePercent' | 'cessRatePercent'> & {
  readonly key: string;
  readonly receiptTotalCost: number | null;
  readonly quantity: number | null;
  readonly taxableValue: number | null;
  readonly ratePercent: number | null;
  readonly cessRatePercent: number | null;
};

export type BillEntry = Omit<SupplierBillPreviewRequest, 'lines' | 'roundOff' | 'documentTotal'> & {
  readonly roundOff: number | null;
  readonly documentTotal: number | null;
  readonly lines: readonly BillEntryLine[];
};

export type BillEntryHeader = Omit<BillEntry, 'lines'>;

export function newBillEntry(supplierId = ''): BillEntry {
  return {
    supplierId,
    supplierDocumentNumber: '',
    supplierDocumentDate: '',
    documentType: 'Invoice',
    bookingDate: null,
    placeOfSupplyStateCode: null,
    reverseCharge: false,
    externalSelfInvoiceNumber: null,
    externalSelfInvoiceDate: null,
    originalBillId: null,
    roundOff: 0,
    documentTotal: null,
    notes: null,
    lines: [],
  };
}

export function newBillEntryLine(): BillEntryLine {
  return {
    key: crypto.randomUUID(),
    receiptTotalCost: null,
    receiptValueId: null,
    itemId: null,
    serviceId: null,
    description: '',
    hsnSac: '',
    uqc: 'NOS',
    quantity: 1,
    supplyClass: 'Taxable',
    taxableValue: null,
    ratePercent: null,
    cessRatePercent: 0,
    taxOverride: null,
    itcEligibility: 'Eligible',
    itcNature: 'Inputs',
  };
}

export function addReceiptLots(entry: BillEntry, lots: readonly UnbilledReceiptLot[]): BillEntry {
  const linked = new Set(entry.lines.map((line) => line.receiptValueId));
  const lines = [...entry.lines];
  for (const lot of lots) {
    if (lines.length >= SUPPLIER_BILL_LINE_LIMIT) break;
    if (linked.has(lot.receiptValueId)) continue;
    linked.add(lot.receiptValueId);
    lines.push({
      ...newBillEntryLine(),
      key: lot.receiptValueId,
      receiptValueId: lot.receiptValueId,
      itemId: lot.itemId,
      description: lot.description,
      hsnSac: lot.hsnSac ?? '',
      uqc: lot.uqc,
      quantity: lot.quantity,
      receiptTotalCost: lot.totalCost,
    });
  }
  return { ...entry, lines };
}

export function supportsLinkedLots(entry: BillEntry): boolean {
  return entry.documentType === 'Invoice' || !entry.lines.some((line) => line.receiptValueId);
}

export function billPreviewRequest(entry: BillEntry): SupplierBillPreviewRequest | null {
  if (
    !entry.supplierId || !entry.supplierDocumentNumber.trim() || !entry.supplierDocumentDate ||
    (entry.bookingDate && entry.supplierDocumentDate > entry.bookingDate) ||
    entry.documentTotal === null || entry.documentTotal < 0 ||
    Math.abs(entry.roundOff ?? 0) > 1 || !entry.lines.length || !supportsLinkedLots(entry)
  ) {
    return null;
  }

  const lines = entry.lines.flatMap(toRequestLine);
  if (lines.length !== entry.lines.length) return null;

  return formatBillPreview(entry, lines, entry.documentTotal);
}

function formatBillPreview(
  entry: BillEntry,
  lines: SupplierBillRequestLine[],
  documentTotal: number,
): SupplierBillPreviewRequest {
  return {
    ...entry,
    supplierDocumentNumber: entry.supplierDocumentNumber.trim(),
    bookingDate: entry.bookingDate || null,
    placeOfSupplyStateCode: entry.placeOfSupplyStateCode || null,
    externalSelfInvoiceNumber: entry.reverseCharge ? entry.externalSelfInvoiceNumber?.trim() || null : null,
    externalSelfInvoiceDate: entry.reverseCharge ? entry.externalSelfInvoiceDate || null : null,
    originalBillId: entry.documentType === 'Invoice' ? null : entry.originalBillId || null,
    lines,
    documentTotal,
    roundOff: entry.roundOff ?? 0,
    notes: entry.notes?.trim() || null,
  };
}

function toRequestLine(line: BillEntryLine): SupplierBillRequestLine[] {
  // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Rest destructuring strips these fields from the outgoing object.
  const { key, receiptTotalCost, quantity, taxableValue, ratePercent, cessRatePercent, ...wire } = line;
  if (
    !wire.description.trim() || !isWellFormedHsnCode(wire.hsnSac) || !wire.uqc ||
    quantity === null || quantity <= 0 || taxableValue === null || taxableValue < 0 ||
    ratePercent === null || ratePercent < 0 || cessRatePercent === null || cessRatePercent < 0 ||
    (wire.taxOverride !== null && wire.taxOverride < 0)
  ) {
    return [];
  }
  return [{
    ...wire,
    description: wire.description.trim(),
    hsnSac: wire.hsnSac.trim(),
    quantity,
    taxableValue,
    ratePercent,
    cessRatePercent,
  }];
}
