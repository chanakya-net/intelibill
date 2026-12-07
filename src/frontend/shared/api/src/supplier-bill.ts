export type SupplierBillDocumentType = 'Invoice' | 'DebitNote' | 'CreditNote';
export type SupplierBillStatus = 'Recorded' | 'Voided';
export type SupplierBillSource = 'Standalone' | 'ReceiptLots' | 'SupplierReturnCredit';
export type SupplierBillPayableEffect = 'Posted' | 'NotPosted' | 'CarriedByReturnCredit';
export type SupplierBillSupplyClass = 'Taxable' | 'NilRated' | 'Exempt' | 'NonGst';
export type SupplierBillItcEligibility = 'Eligible' | 'Ineligible17_5' | 'ReversalRule42_43' | 'IneligibleOther';
export type SupplierBillItcNature = 'Inputs' | 'InputServices' | 'CapitalGoods';

export interface SupplierBillRequestLine {
  readonly receiptValueId: string | null;
  readonly itemId: string | null;
  readonly serviceId: string | null;
  readonly description: string;
  readonly hsnSac: string;
  readonly uqc: string;
  readonly quantity: number;
  readonly supplyClass: SupplierBillSupplyClass;
  readonly taxableValue: number;
  readonly ratePercent: number;
  readonly cessRatePercent: number;
  readonly taxOverride: number | null;
  readonly itcEligibility: SupplierBillItcEligibility;
  readonly itcNature: SupplierBillItcNature;
}

export interface SupplierBillPreviewRequest {
  readonly supplierId: string;
  readonly documentType: SupplierBillDocumentType;
  readonly supplierDocumentNumber: string;
  readonly supplierDocumentDate: string;
  readonly bookingDate: string | null;
  readonly placeOfSupplyStateCode: string | null;
  readonly reverseCharge: boolean;
  readonly externalSelfInvoiceNumber: string | null;
  readonly externalSelfInvoiceDate: string | null;
  readonly originalBillId: string | null;
  readonly roundOff: number;
  readonly documentTotal: number;
  readonly notes: string | null;
  readonly lines: readonly SupplierBillRequestLine[];
}

export interface SupplierBillRecordRequest extends SupplierBillPreviewRequest {
  readonly operationKey: string;
}

export interface SupplierBillVoidRequest {
  readonly operationKey: string;
  readonly reason: string;
}

export interface SupplierBillWriteResult {
  readonly id: string;
}

export interface SupplierBillListItem {
  readonly id: string;
  readonly supplierId: string;
  readonly supplierLegalName: string;
  readonly documentType: SupplierBillDocumentType;
  readonly source: SupplierBillSource;
  readonly supplierDocumentNumber: string;
  readonly supplierDocumentDate: string;
  readonly bookingDate: string;
  readonly returnPeriod: number;
  readonly documentTotal: number;
  readonly payableAmount: number;
  readonly payableEffect: SupplierBillPayableEffect;
  readonly status: SupplierBillStatus;
  readonly reverseCharge: boolean;
}

export interface SupplierBillLine extends Omit<SupplierBillRequestLine, 'taxOverride'> {
  readonly id: string;
  readonly lineNumber: number;
  readonly igst: number;
  readonly cgst: number;
  readonly sgstUtgst: number;
  readonly isUtgst: boolean;
  readonly cess: number;
  readonly lineTotal: number;
  readonly itcIgst: number;
  readonly itcCgst: number;
  readonly itcSgstUtgst: number;
  readonly itcCess: number;
}

export interface SupplierBillDetail extends SupplierBillListItem {
  readonly fiscalYearStart: string;
  readonly originalBillId: string | null;
  readonly originalDocumentNumber: string | null;
  readonly originalDocumentDate: string | null;
  readonly supplierGstin: string | null;
  readonly supplierStateCode: string | null;
  readonly supplierRegistrationType: string;
  readonly recipientGstin: string | null;
  readonly recipientStateCode: string;
  readonly recipientTaxRegime: string;
  readonly placeOfSupplyStateCode: string;
  readonly isInterstate: boolean;
  readonly taxableTotal: number;
  readonly igstTotal: number;
  readonly cgstTotal: number;
  readonly sgstUtgstTotal: number;
  readonly cessTotal: number;
  readonly roundOff: number;
  readonly externalSelfInvoiceNumber: string | null;
  readonly externalSelfInvoiceDate: string | null;
  readonly notes: string | null;
  readonly voidedAt: string | null;
  readonly voidReason: string | null;
  readonly totalMatchesEntered: boolean;
  readonly itcTimeBarred?: boolean;
  readonly lines: readonly SupplierBillLine[];
}

export interface SupplierBillPage {
  readonly items: readonly SupplierBillListItem[];
  readonly nextCursor: string | null;
}

export interface SupplierBillQuery {
  readonly supplierId?: string;
  readonly status?: SupplierBillStatus;
  readonly documentType?: SupplierBillDocumentType;
  readonly fromDate?: string;
  readonly toDate?: string;
  readonly cursor?: string;
  readonly pageSize?: number;
}

export interface UnbilledReceiptLot {
  readonly receiptValueId: string;
  readonly itemId: string;
  readonly description: string;
  readonly hsnSac: string | null;
  readonly uqc: string;
  readonly quantity: number;
  readonly totalCost: number;
  readonly batchNumber?: string | null;
  readonly inventoryBatchId?: string | null;
  readonly receiptDate: string;
  readonly purchaseOrderId?: string | null;
  readonly purchaseOrderReceiptId?: string | null;
}

export interface UnbilledReceiptLotQuery {
  readonly supplierId: string;
  readonly purchaseOrderId?: string;
  readonly purchaseOrderReceiptId?: string;
  readonly receiptValueIds?: string;
  readonly cursor?: string;
  readonly pageSize?: number;
}

export interface UnbilledReceiptLotPage {
  readonly items: readonly UnbilledReceiptLot[];
  readonly nextCursor: string | null;
}
