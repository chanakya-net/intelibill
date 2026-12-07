import type { LocalizedError } from '../../../core/i18n/api-error-message.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import type {
  PurchaseOrderDetail,
  ReceivePurchaseOrderLineRequest,
  ReceivePurchaseOrderRequest,
} from './purchase-order.service';

export interface ReceivingCorrelation {
  readonly scope: ShopScope;
  readonly purchaseOrderId: string;
  readonly operationId: string;
}
export interface ReceivingRowError {
  readonly clientLineId?: string;
  readonly field?: string;
  readonly code: string;
  readonly messageKey: string;
}
// InputNumber can hold null while the operator is editing. Dates stay local date-only strings.
export type ReceivingEditableLine = Omit<
  ReceivePurchaseOrderLineRequest,
  'clientLineId' | 'quantity' | 'totalPurchaseCost' | 'mrp' | 'salesPrice' | 'taxRatePercent'
> & {
  readonly clientLineId: string;
  readonly quantity: number | null;
  readonly totalPurchaseCost: number | null;
  readonly mrp: number | null;
  readonly salesPrice: number | null;
  readonly taxRatePercent: number | null;
};
export interface ReceivingEditableDraft {
  readonly referenceNumber: string;
  readonly notes: string;
  readonly receivedAt: string | null;
  readonly lines: readonly ReceivingEditableLine[];
}
export interface ReceivingDraftRecord {
  readonly schemaVersion: 1;
  readonly userId: string;
  readonly shopId: string;
  readonly purchaseOrderId: string;
  readonly revision: number;
  readonly draft: ReceivingEditableDraft;
  readonly pending: null | {
    readonly operationId: string;
    readonly payload: ReceivePurchaseOrderRequest;
    readonly status: 'sending' | 'unknown';
  };
  readonly confirmedOperationId: string | null;
  readonly updatedAt: string;
}
export interface ReceivingCommand {
  readonly correlation: ReceivingCorrelation;
  readonly payload: ReceivePurchaseOrderRequest;
  readonly recovery: boolean;
}
export interface ReceiptBillEntry {
  readonly supplierId: string;
  readonly lotIds: string;
  readonly purchaseOrderReceiptId: string;
  readonly purchaseOrderId: string;
}

export interface ReceivingOperationState {
  readonly billEntry?: ReceiptBillEntry;
  readonly correlation: ReceivingCorrelation;
  readonly status: 'sending' | 'checking' | 'confirmed' | 'rejected' | 'unknown';
  readonly localizedError?: LocalizedError;
  readonly errorMessage: string;
  readonly rowErrors: readonly ReceivingRowError[];
}
export function receivingKey(c: ReceivingCorrelation): string {
  return JSON.stringify([
    c.scope.userId,
    c.scope.shopId,
    c.scope.epoch,
    c.purchaseOrderId,
    c.operationId,
  ]);
}

export function receiptBillEntry(order: PurchaseOrderDetail, request: ReceivePurchaseOrderRequest): ReceiptBillEntry | undefined {
  if (!order.supplierId || !request.lines.length) return;
  const clientIds = new Set(request.lines.map((line) => line.clientLineId));
  const receipt = order.receipts?.find((item) =>
    item.lines.length === clientIds.size && item.lines.every((line) => line.clientLineId && clientIds.has(line.clientLineId)),
  );
  const lotIds = receipt?.lines
    .filter((line) => !line.supplierBillId && !line.batchVoided)
    .map((line) => line.receiptValueId)
    .filter(Boolean)
    .join(',');
  return lotIds && receipt
    ? { supplierId: order.supplierId, lotIds, purchaseOrderId: order.purchaseOrderId, purchaseOrderReceiptId: receipt.receiptId }
    : undefined;
}
