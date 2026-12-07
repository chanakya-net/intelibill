import type { GstSupplyClass } from '../../../shared/gst/gst-supply-class';
import type {
  InvoiceDocumentBuyer,
  InvoiceDocumentSeller,
  InvoiceDocumentType,
  TaxComponent,
} from './sale.models';

export type GstCreditNoteStatus = 'Issued' | 'Cancelled';
export type GstCreditNoteReason = 'SalesReturn';

export interface GstCreditNoteSummary {
  readonly number: string;
  /** India business date, YYYY-MM-DD. */
  readonly businessDate: string;
  readonly status: GstCreditNoteStatus;
  readonly noteValue: number;
}

export interface OriginalInvoiceReference {
  readonly number: string;
  /** India business date, YYYY-MM-DD. */
  readonly businessDate: string;
  readonly documentType: InvoiceDocumentType;
  readonly fiscalYearStart: number;
  readonly invoiceTotal: number;
}

export interface CreditNoteDocumentLine {
  readonly lineNumber: number;
  readonly originalLineNumber: number;
  readonly saleItemId: string;
  readonly description: string;
  readonly hsnOrSac: string | null;
  readonly uom: string;
  readonly quantity: number;
  readonly taxableValue: number;
  readonly taxRatePercent: number;
  readonly supplyClass: GstSupplyClass;
  readonly taxComponents: readonly TaxComponent[];
  readonly lineTotal: number;
}

export interface CreditNoteTotals {
  readonly taxableValue: number;
  readonly exemptValue: number;
  readonly components: readonly TaxComponent[];
  readonly totalTax: number;
  readonly noteValue: number;
}

/** Frozen GST credit note snapshot issued from a sale return (mirrors backend IssuedCreditNoteSnapshot). */
export interface GstCreditNoteDocument {
  readonly version: 1;
  readonly nature: 'CreditNote';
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
  readonly original: OriginalInvoiceReference;
  readonly reason: GstCreditNoteReason;
  readonly lines: readonly CreditNoteDocumentLine[];
  readonly totals: CreditNoteTotals;
  /** The component split rule, e.g. 'component-split/1'. */
  readonly taxCalculation: string;
}

/** Response returned by GET api/sales/returns/{saleReturnId}/credit-note. */
export interface GstCreditNoteDocumentDto {
  readonly saleReturnId: string;
  readonly returnNumber: string;
  readonly status: GstCreditNoteStatus;
  readonly voidedAt: string | null;
  readonly voidReason: string | null;
  readonly document: GstCreditNoteDocument;
}
