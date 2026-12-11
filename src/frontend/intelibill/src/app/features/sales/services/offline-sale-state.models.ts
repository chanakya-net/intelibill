import type { OfflineSaleSelection } from './offline-sale-catalog';

export interface OfflineSubmitRequest {
  readonly clientSaleId: string;
  readonly paymentMethod: number;
  readonly paidAmount: number;
  readonly dueAmount: number;
  readonly totalAmount: number;
  readonly customerId: string | null;
  readonly customerName: string | null;
  readonly customerPhone: string | null;
  readonly selectedCustomerId: string | null;
  readonly saleDiscountType: 0 | 1 | 2;
  readonly saleDiscountValue: number;
  readonly lines: readonly OfflineSaleSelection[];
}

export interface OfflineSaleSubmitSuccess {
  readonly ok: true;
  readonly confirmation: {
    readonly invoiceNumber: string;
    readonly grandTotal: number;
    readonly clientSaleId: string;
  };
}

export interface OfflineSaleSubmitFailure {
  readonly ok: false;
  readonly errorKey: string;
  /** The verified signed instant offline permission ended at, when that is why the sale was refused. */
  readonly reconnectBy?: string;
}

export type OfflineSaleSubmitResult = OfflineSaleSubmitSuccess | OfflineSaleSubmitFailure;

export class OfflineSalePreviewError extends Error {}

export interface OfflineSalePreviewContext {
  readonly paymentMethod: number;
  readonly paidAmount: number;
  readonly customerId: string | null;
  readonly customerName: string | null;
  readonly customerPhone: string | null;
  readonly saleDiscountType: 0 | 1 | 2;
  readonly saleDiscountValue: number;
}
