import type { GstSupplyClass, GstTurnoverBand } from '../../../shared/gst/gst-supply-class';

// ─── Issued GST document (snapshot version 2) ─────────────────────────────────
// Frozen at posting; prints render only from it. Enums travel as their names.

export type InvoiceDocumentType =
  | 'TaxInvoice'
  | 'InvoiceCumBillOfSupply'
  | 'BillOfSupply'
  | 'Receipt';
export type InvoiceSellerTaxRegime = 'Regular' | 'Composition' | 'Unregistered';
export type TaxComponentKind = 'Cgst' | 'Sgst' | 'Utgst' | 'Igst' | 'Cess';
export type InvoiceDeclaration =
  | 'CompositionTaxablePerson'
  | 'EInvoiceExemption'
  | 'NotRegisteredUnderGst';

export interface TaxComponent {
  readonly kind: TaxComponentKind;
  readonly ratePercent: number;
  readonly taxableBase: number;
  readonly amount: number;
}

export interface InvoiceDocumentSeller {
  readonly legalName: string;
  readonly tradeName: string;
  readonly address: string;
  readonly stateCode: string;
  readonly stateName: string;
  readonly gstin: string | null;
  readonly taxRegime: InvoiceSellerTaxRegime;
}

export type InvoiceEInvoiceStatus = 'NotAttested' | 'BelowThreshold' | 'Exempt' | 'Required';

/** The seller identity and capability a shop had when it reserved an invoice lease. */
export interface InvoiceSellerProfile {
  readonly seller: InvoiceDocumentSeller;
  readonly eInvoiceStatus: InvoiceEInvoiceStatus;
  readonly seriesCode: string;
  readonly turnoverBand?: GstTurnoverBand | null;
}

export interface InvoiceDocumentBuyer {
  readonly name: string | null;
  readonly phone: string | null;
  readonly address: string | null;
  readonly gstin: string | null;
  readonly stateCode: string | null;
  readonly stateName: string | null;
}

export interface InvoiceDocumentLine {
  readonly lineNumber: number;
  readonly description: string;
  readonly hsnOrSac: string | null;
  readonly uom: string;
  readonly quantity: number;
  readonly unitPrice: number;
  readonly discountAmount: number;
  readonly taxableValue: number;
  readonly taxRatePercent: number;
  readonly isExempt: boolean;
  readonly taxComponents: readonly TaxComponent[];
  readonly lineTotal: number;
  readonly supplyClass?: GstSupplyClass | null;
  readonly saleItemId?: string | null;
}

export interface InvoiceDocumentTotals {
  readonly taxableValue: number;
  readonly exemptValue: number;
  readonly components: readonly TaxComponent[];
  readonly totalTax: number;
  readonly roundingAdjustment: number;
  readonly invoiceTotal: number;
}

export interface InvoiceDocument {
  readonly version: 2 | 3;
  readonly documentType: InvoiceDocumentType;
  readonly issuedAt: string;
  /** India business date, YYYY-MM-DD. */
  readonly businessDate: string;
  readonly fiscalYearStart: number;
  readonly seriesCode: string;
  readonly number: string;
  readonly seller: InvoiceDocumentSeller;
  readonly buyer: InvoiceDocumentBuyer;
  readonly placeOfSupplyStateCode: string;
  readonly placeOfSupplyStateName: string;
  readonly isInterstate: boolean;
  readonly reverseCharge: boolean;
  readonly lines: readonly InvoiceDocumentLine[];
  readonly totals: InvoiceDocumentTotals;
  readonly declarations: readonly InvoiceDeclaration[];
  readonly signatureMode: 'AuthorisedSignatory';
  /** The component split rule, e.g. 'component-split/1'. */
  readonly taxCalculation: string;
}
