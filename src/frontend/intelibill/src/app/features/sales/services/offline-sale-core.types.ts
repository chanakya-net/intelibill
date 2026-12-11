import type { OfflineExpiryLineEvidence } from '../../expiry/services/expiry.models';
import type { TillPostingContext, TenderLine } from '../../tills/services/till.models';
import type { GstSupplyClass } from '../../../shared/gst/gst-supply-class';
import type { InstantDiscountRequest, InvoiceDocument } from './sale.models';

export type OfflineSaleQueueStatus =
  | 'Pending'
  | 'Syncing'
  | 'Synced'
  | 'SyncedWithWarnings'
  | 'NeedsReview'
  | 'Failed';

export interface OfflineSalePricingLineInput {
  readonly clientLineId?: string;
  readonly inventoryBatchId: string;
  readonly itemId: string;
  readonly barcode: string;
  readonly itemName: string;
  readonly batchNumber: string;
  readonly quantity: number;
  readonly salesPrice: number;
  readonly mrp: number;
  readonly costPrice: number;
  readonly taxRatePercent: number;
  readonly taxIncluded: boolean;
  readonly itemDiscount: InstantDiscountRequest;
  readonly hsnCode: string | null;
  readonly lineType?: 'goods' | 'service';
  readonly serviceId?: string | null;
}

export interface OfflineSalePricingRuleInput {
  readonly ruleId: string;
  readonly ruleType: string;
  readonly inventoryBatchId?: string | null;
  readonly percentage: number;
  readonly thresholdAmount?: number | null;
  readonly startsAt?: string | null;
  readonly endsAt?: string | null;
}

export interface OfflineSalePricingInput {
  readonly soldAt: string;
  readonly paymentMethod: number;
  readonly paidAmount: number;
  readonly customerId: string | null;
  readonly customerName: string | null;
  readonly customerPhone: string | null;
  readonly saleDiscount: InstantDiscountRequest;
  readonly lines: readonly OfflineSalePricingLineInput[];
  readonly rules: readonly OfflineSalePricingRuleInput[];
}

export interface OfflineFrozenSaleLine {
  readonly expiryEvidence?: OfflineExpiryLineEvidence | null;
  readonly clientLineId: string;
  readonly inventoryBatchId: string;
  readonly itemId: string;
  readonly barcode: string;
  readonly itemName: string;
  readonly batchNumber: string;
  readonly quantity: number;
  readonly salesPrice: number;
  readonly mrp: number;
  readonly costPrice: number;
  readonly taxRatePercent: number;
  readonly taxIncluded: boolean;
  readonly hsnCode: string | null;
  /** The unit printed on the issued document (UQC); absent on lines frozen before units, which print NOS. */
  readonly documentUnit?: string;
  readonly supplyClass?: GstSupplyClass;
  readonly preTaxAmount: number;
  readonly itemDiscountAmount: number;
  readonly saleDiscountAmount: number;
  readonly taxableAmount: number;
  readonly taxAmount: number;
  readonly lineTotal: number;
  readonly configuredRuleId: string | null;
  readonly configuredRulePercentage?: number | null;
  readonly itemDiscountOverrideType?: number;
  readonly itemDiscountOverrideValue?: number;
  readonly lineType: 'goods' | 'service';
  readonly serviceId: string | null;
}

export interface OfflineFrozenSaleTotals {
  /** Sum of pre-tax line amounts. */
  readonly subtotalBeforeDiscount: number;
  readonly totalBeforeDiscount: number;
  readonly totalDiscount: number;
  readonly totalTax: number;
  readonly grandTotal: number;
  readonly paidAmount: number;
  readonly dueAmount: number;
}

export interface OfflineFrozenSalePricing {
  /** Arithmetic contract the amounts were frozen under. */
  readonly calculationVersion: number;
  readonly lines: readonly OfflineFrozenSaleLine[];
  readonly totals: OfflineFrozenSaleTotals;
  readonly saleDiscountOverrideType?: number;
  readonly saleDiscountOverrideValue?: number;
  readonly configuredSaleRuleId?: string | null;
  readonly configuredSaleRuleType?: string | null;
  readonly configuredSaleRulePercentage?: number | null;
  readonly configuredSaleRuleThresholdAmount?: number | null;
}

/**
 * The offline permission an invoice was issued under, copied byte for byte from the verified permit at issue time.
 * Version 1. Never added to, or recomputed for, an invoice that was queued without it.
 */
export interface OfflineSaleLicenceEvidence {
  readonly version: 1;
  readonly permitId: string;
  readonly grantId: string;
  readonly grantSha256: string;
  readonly leaseId: string;
  readonly snapshotId: string;
  readonly keyId: string;
  /** The original compact token, exactly as the server signed it. */
  readonly signedPermit: string;
}

export interface OfflineQueuedSalePayload {
  readonly till?: TillPostingContext;
  readonly tenderLines?: TenderLine[];
  readonly tillBusinessDate?: string;
  readonly tillCashierId?: string;
  readonly clientSaleId: string;
  readonly idempotencyKey: string;
  readonly shopId: string;
  readonly deviceId: string;
  readonly invoiceNumber: string;
  readonly soldAt: string;
  readonly pricing: OfflineFrozenSalePricing;
  readonly paymentMethod: number;
  readonly customerId: string | null;
  readonly customerName: string | null;
  readonly customerPhone: string | null;
  /** Signed-in user who issued the invoice. */
  readonly issuedByUserId: string;
  /**
   * The document the invoice was issued as, frozen once at finalization from the lease's seller profile; every print
   * and reprint renders it. Absent on payloads queued before devices issued documents (legacy).
   */
  readonly document?: InvoiceDocument | null;
  /** Only receipts issued with lease-based final-price pricing send frozen receipt particulars. */
  readonly syncReceipt?: true;
  /** Absent on payloads queued before offline issuance required a signed permit (legacy); never backfilled. */
  readonly licenceEvidence?: OfflineSaleLicenceEvidence;
}

export interface OfflineArithmeticMismatch {
  readonly path: string;
  readonly supplied: number | null;
  readonly expected: number | null;
  readonly code: string;
}

export interface OfflineSaleSyncAttemptMeta {
  readonly attemptedAt: string;
  readonly ok: boolean;
  readonly errorCode?: string;
  readonly errorMessage?: string;
}

export interface OfflineQueuedSaleRecord {
  readonly key: string;
  readonly shopId: string;
  readonly deviceId: string;
  readonly clientSaleId: string;
  readonly idempotencyKey: string;
  readonly invoiceNumber: string;
  readonly soldAt: string;
  readonly payload: OfflineQueuedSalePayload;
  readonly status: OfflineSaleQueueStatus;
  readonly warnings: readonly string[];
  readonly errorCode: string | null;
  readonly errorMessage: string | null;
  readonly serverSaleId: string | null;
  /** Server reconciliation case for a NeedsReview result; absent on records synced before cases were returned. */
  readonly reviewCaseId?: string | null;
  readonly mismatches?: readonly OfflineArithmeticMismatch[];
  readonly createdAt: string;
  readonly updatedAt: string;
  readonly syncAttemptCount: number;
  readonly lastSyncAttemptAt: string | null;
  readonly syncAttempts: readonly OfflineSaleSyncAttemptMeta[];
}

export interface OfflineQueueSyncResult {
  readonly status: Extract<
    OfflineSaleQueueStatus,
    'Synced' | 'SyncedWithWarnings' | 'NeedsReview' | 'Failed'
  >;
  readonly warnings?: readonly string[];
  readonly errorCode?: string | null;
  readonly errorMessage?: string | null;
  readonly serverSaleId?: string | null;
  readonly reviewCaseId?: string | null;
  readonly mismatches?: readonly OfflineArithmeticMismatch[];
}
