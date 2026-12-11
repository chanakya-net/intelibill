import type { SupplierBillItcEligibility, SupplierBillItcNature } from '@intelibill/api';

import type { GstSupplyClass } from '../../../shared/gst/gst-supply-class';
import type { ExpenseTreatment } from './expense.service';

export type ExpenseGstSupplierType = 'Regular' | 'Composition' | 'Unregistered' | 'Overseas' | 'Sez';

export interface ExpenseGstRequest {
  readonly supplierId?: string | null;
  readonly supplierName?: string | null;
  readonly supplierGstin?: string | null;
  readonly supplierStateCode?: string | null;
  readonly supplierRegistrationType?: ExpenseGstSupplierType | null;
  readonly billNumber: string;
  readonly billDate: string;
  readonly hsnSac: string;
  readonly placeOfSupplyStateCode?: string | null;
  readonly reverseCharge: boolean;
  readonly supplyClass: GstSupplyClass;
  readonly taxableValue: number;
  readonly ratePercent: number;
  readonly cessRatePercent?: number;
  readonly taxOverride?: number | null;
  readonly itcEligibility: SupplierBillItcEligibility;
  readonly itcNature: SupplierBillItcNature;
  readonly externalSelfInvoiceNumber?: string | null;
  readonly externalSelfInvoiceDate?: string | null;
}

export interface ExpenseGstDto extends ExpenseGstRequest {
  readonly igst: number;
  readonly cgst: number;
  readonly sgstUtgst: number;
  readonly cess: number;
  readonly isUtgst: boolean;
  readonly isInterstate: boolean;
}

export interface ExpenseGstSupplierOption {
  readonly supplierId: string;
  readonly name: string;
  readonly gstin: string | null;
  readonly stateCode: string | null;
}

export type ExpenseGstDraft = Omit<ExpenseGstRequest, 'taxableValue' | 'ratePercent' | 'cessRatePercent'> & {
  readonly taxableValue: number | null;
  readonly ratePercent: number | null;
  readonly cessRatePercent: number | null;
};

export function blankExpenseGst(): ExpenseGstDraft {
  return {
    supplierId: null,
    supplierName: null,
    supplierGstin: null,
    supplierStateCode: null,
    supplierRegistrationType: 'Unregistered',
    billNumber: '',
    billDate: '',
    hsnSac: '',
    placeOfSupplyStateCode: null,
    reverseCharge: false,
    supplyClass: 'Taxable',
    taxableValue: null,
    ratePercent: null,
    cessRatePercent: 0,
    taxOverride: null,
    itcEligibility: 'Eligible',
    itcNature: 'InputServices',
    externalSelfInvoiceNumber: null,
    externalSelfInvoiceDate: null,
  };
}

export function expenseGstFromDto(dto: ExpenseGstDto): ExpenseGstDraft {
  // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Rest destructuring strips these fields from the outgoing object.
  const { igst, cgst, sgstUtgst, cess, isUtgst, isInterstate, ...draft } = dto;
  return { ...draft, cessRatePercent: draft.cessRatePercent ?? 0 };
}

export function supportsExpenseGst(treatment: ExpenseTreatment): boolean {
  return treatment === 'Operating' || treatment === 'CapitalOrOtherExcluded';
}

export function expenseGstAmounts(line: Pick<ExpenseGstDraft,
  'taxableValue' | 'ratePercent' | 'cessRatePercent' | 'taxOverride' | 'reverseCharge'
>) {
  if (line.taxableValue === null || line.ratePercent === null) return null;
  const taxable = toPaise(line.taxableValue);
  const rate = toPaise(line.ratePercent);
  const cessRate = toPaise(line.cessRatePercent ?? 0);
  const override = line.taxOverride == null ? undefined : toPaise(line.taxOverride);
  if (taxable === null || rate === null || cessRate === null || override === null) return null;
  const tax = override ?? roundedPercent(taxable, rate);
  const cess = roundedPercent(taxable, cessRate);
  const total = line.reverseCharge ? taxable : taxable + tax + cess;
  return { taxPaise: tax, cess: Number(cess) / 100, total: Number(total) / 100 };
}

function toPaise(value: number): bigint | null {
  const paise = Math.round(value * 100);
  if (!Number.isSafeInteger(paise) || value < 0 || paise / 100 !== value) return null;
  return BigInt(paise);
}

function roundedPercent(amount: bigint, rate: bigint): bigint {
  return (amount * rate + 5_000n) / 10_000n;
}

// eslint-disable-next-line complexity -- Preserve short-circuit validation before building tax fields.
export function expenseGstPayload(draft: ExpenseGstDraft): ExpenseGstRequest | null {
  const { taxableValue, ratePercent, ...fields } = draft;
  const supplierGstin = fields.supplierGstin?.trim().toUpperCase() || null;
  const supplierStateCode = fields.supplierStateCode || null;

  if (!fields.billNumber.trim() || !fields.billDate || !/^(\d{4}|\d{6}|\d{8})$/.test(fields.hsnSac.trim()) ||
      (fields.itcNature === 'InputServices' && !/^99\d{4}$/.test(fields.hsnSac.trim())) ||
      taxableValue === null || ratePercent === null || !expenseGstAmounts(draft) ||
      (!fields.supplierId && (!fields.supplierName?.trim() || (!supplierStateCode && !supplierGstin)))) {
    return null;
  }

  return formatGstPayload(draft, taxableValue, ratePercent, supplierGstin, supplierStateCode);
}

function formatGstPayload(
  fields: ExpenseGstDraft,
  taxableValue: number,
  ratePercent: number,
  supplierGstin: string | null,
  supplierStateCode: string | null,
): ExpenseGstRequest {
  const { cessRatePercent } = fields;
  const linkedSupplier = fields.supplierId ? { supplierId: fields.supplierId } : {
    supplierName: fields.supplierName?.trim(),
    supplierGstin,
    supplierStateCode,
    supplierRegistrationType: fields.supplierRegistrationType || (supplierGstin ? 'Regular' : 'Unregistered'),
  };

  return {
    ...linkedSupplier,
    billNumber: fields.billNumber.trim(),
    billDate: fields.billDate,
    hsnSac: fields.hsnSac.trim(),
    placeOfSupplyStateCode: fields.placeOfSupplyStateCode || null,
    reverseCharge: fields.reverseCharge,
    supplyClass: fields.supplyClass,
    taxableValue,
    ratePercent,
    cessRatePercent: cessRatePercent ?? 0,
    taxOverride: fields.taxOverride ?? null,
    itcEligibility: fields.itcEligibility,
    itcNature: fields.itcNature,
    externalSelfInvoiceNumber: fields.reverseCharge ? fields.externalSelfInvoiceNumber?.trim() || null : null,
    externalSelfInvoiceDate: fields.reverseCharge ? fields.externalSelfInvoiceDate || null : null,
  };
}
