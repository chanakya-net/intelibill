export type SupplierReturnAction = 'shipment' | 'credit' | 'reversal';
export interface SupplierReturnLineInput {
  receiptValueId: string;
  expectedReceiptVersion: number;
  expectedBatchVersion: number;
  quantity: number;
  proposedCreditAmount: number;
}
export interface SupplierReturnRequest {
  operationKey: string;
  supplierId: string;
  reason: string;
  creditAccepted: boolean;
  supplierReference: string | null;
  lines: SupplierReturnLineInput[];
}
export interface SupplierReturnCreditRequest {
  operationKey: string;
  expectedVersion: number;
  reason: string;
  supplierReference: string | null;
  lines: { returnLineId: string; acceptedAmount: number }[];
  creditNotes?: readonly SupplierReturnCreditNoteInput[];
}
export interface ReceiptReversalRequest {
  operationKey: string;
  reason: string;
  expectedReceiptVersion: number;
  expectedBatchVersion: number;
}
export interface GroupReceiptReversalRequest {
  operationKey: string;
  reason: string;
  lines: Pick<
    SupplierReturnLineInput,
    'receiptValueId' | 'expectedReceiptVersion' | 'expectedBatchVersion'
  >[];
}
export type SupplierReturnMutationPayload =
  | SupplierReturnRequest
  | SupplierReturnCreditRequest
  | ReceiptReversalRequest
  | GroupReceiptReversalRequest;
export interface SupplierReturnEditableDraft {
  actionKind: SupplierReturnAction;
  payload:
    | Omit<SupplierReturnRequest, 'operationKey'>
    | Omit<SupplierReturnCreditRequest, 'operationKey'>
    | Omit<ReceiptReversalRequest, 'operationKey'>
    | Omit<GroupReceiptReversalRequest, 'operationKey'>;
}
export interface SupplierReturnDraftRecord {
  schemaVersion: 1;
  userId: string;
  shopId: string;
  targetId: string;
  revision: number;
  draft: SupplierReturnEditableDraft;
  pending: null | {
    operationKey: string;
    payload: SupplierReturnMutationPayload;
    status: 'sending' | 'unknown';
  };
  confirmedOperationKey: string | null;
  updatedAt: string;
}
export interface SupplierReturnLine {
  currentOriginalBillId?: string | null;
  batchNumberSnapshot?: string | null;
  returnLineId: string;
  receiptValueId: string;
  inventoryBatchId: string;
  itemId: string;
  purchaseOrderReceiptLineId: string | null;
  quantity: number;
  proposedCreditAmount: number;
  receivedQuantity: number;
  effectiveTotalCost: number;
  itemName: string;
  uqc: string;
  sourceReference: string | null;
  stockTransactionId: string;
  acceptedAmount: number | null;
  supplierLedgerEntryId: string | null;
}
export interface SupplierReturnHistoryPage {
  readonly items: readonly SupplierReturnDetail[];
  readonly totalCount: number;
  readonly pageNumber: number;
  readonly pageSize: number;
}

export interface SupplierReturnHistoryQuery {
  readonly supplierId: string;
  readonly status: '' | 'PendingSupplierCredit' | 'CreditAccepted';
  readonly search: string;
  readonly page: number;
  readonly pageSize: number;
}

export interface SupplierReturnDetail {
  returnId: string;
  debitNote?: SupplierReturnDebitNote | null;
  creditNotes?: readonly SupplierReturnCreditNoteSummary[];
  supplierId: string;
  returnNumber: string;
  status: 'PendingSupplierCredit' | 'CreditAccepted';
  version: number;
  reason: string;
  shippedAt: string;
  businessDate: string;
  businessTimeZoneId: string;
  shopName: string;
  supplierName: string;
  lines: SupplierReturnLine[];
  credit: null | {
    creditId: string;
    acceptedAt: string;
    businessDate: string;
    acceptedBy: string;
    reason: string;
    supplierReference: string | null;
  };
}
export interface ReceiptReversalLot {
  reversalId: string;
  receiptValueId: string;
  quantity: number;
  effectiveAmount: number;
  stockTransactionId: string;
  supplierLedgerEntryId: string | null;
  reversedAt: string;
  reason: string;
}
export interface ReceiptReversalResult {
  lots: ReceiptReversalLot[];
}
export interface PurchaseReceiptDetail {
  supplierBillId?: string | null;
  receiptValueId: string;
  inventoryBatchId: string;
  itemId: string;
  supplierId: string | null;
  purchaseOrderReceiptLineId: string | null;
  batchNumber: string;
  itemName: string;
  uqc: string;
  quantityScale: number;
  receiptVersion: number;
  batchVersion: number;
  receivedQuantity: number;
  availableQuantity: number;
  returnedQuantity: number;
  reversedQuantity: number;
  netRetainedQuantity: number;
  returnableQuantity: number;
  effectiveTotalCost: number | null;
  returnCreditAmount: number;
  allocatedPaymentAmount: number;
  netPayableAmount: number;
  outstandingAmount: number;
  supplierCreditAmount: number;
  suggestedCreditAmount: number;
  isVoided: boolean;
  reversalEligibilityReasons: string[];
  returns: SupplierReturnDetail[];
  reversals: ReceiptReversalLot[];
}

export interface SupplierReturnCreditNoteLineInput {
  readonly returnLineId: string;
  readonly taxableValue: number | null;
  readonly taxOverride?: number | null;
  readonly cess?: number | null;
}

export interface SupplierReturnCreditNoteInput {
  readonly originalBillId: string;
  readonly supplierDocumentNumber: string;
  readonly supplierDocumentDate: string;
  readonly roundOff?: number;
  readonly lines: readonly SupplierReturnCreditNoteLineInput[];
}

export interface SupplierReturnCreditNoteSummary {
  readonly id: string;
  readonly originalBillId: string;
  readonly supplierDocumentNumber: string;
  readonly supplierDocumentDate: string;
  readonly documentTotal: number;
}

export interface SupplierReturnDebitNote {
  readonly number: string;
  readonly businessDate: string;
  readonly shopName: string;
  readonly shopGstin: string | null;
  readonly shopStateCode: string | null;
  readonly supplierName: string;
  readonly supplierGstin: string | null;
  readonly supplierStateCode: string | null;
  readonly reason: string;
  readonly total: number;
  readonly lines: readonly SupplierReturnDebitNoteLine[];
}

export interface SupplierReturnDebitNoteLine {
  readonly returnLineId: string;
  readonly receiptValueId: string;
  readonly description: string;
  readonly hsnSac: string | null;
  readonly uqc: string;
  readonly quantity: number;
  readonly originalBillId: string | null;
  readonly originalDocumentNumber: string | null;
  readonly originalDocumentDate: string | null;
  readonly taxableValue: number;
  readonly ratePercent: number;
  readonly cessRatePercent: number;
  readonly igst: number;
  readonly cgst: number;
  readonly sgstUtgst: number;
  readonly cess: number;
  readonly total: number;
  readonly reverseCharge: boolean;
}
