import type { OfflineIssuanceRefusal } from './offline-issuance-authority.service';
import type { OfflineSaleSelection } from './offline-sale-catalog';
import type { OfflineQueuedSalePayload, OfflineSalePricingInput } from './offline-sale-core.types';

export interface OfflineFinalizeRequest {
  readonly clientSaleId: string;
  readonly quotedTotal: number;
  readonly expectedEpoch?: number;
  readonly expectedSessionId?: string | null;
  readonly tillEvidence?: Pick<
    OfflineQueuedSalePayload,
    'till' | 'tenderLines' | 'tillBusinessDate' | 'tillCashierId'
  >;
  readonly shopId: string;
  readonly deviceId: string;
  readonly fiscalYear: string;
  readonly pricingInput: Omit<OfflineSalePricingInput, 'lines' | 'rules'> & { readonly lines: readonly OfflineSaleSelection[] };
  readonly maxSnapshotAgeMs: number;
}

export type OfflineFinalizeFailureReason =
  /** Offline permission: forged, missing or out-of-scope permit; outside its signed window; clocks not trustworthy. */
  | OfflineIssuanceRefusal
  | 'EXPIRY_REFRESH_REQUIRED'
  | 'EXPIRY_BLOCKED'
  | 'EXPIRY_ONLINE_APPROVAL_REQUIRED'
  | 'TILL_CONTEXT_INVALID'
  | 'BELOW_RECORDED_COST'
  | 'SNAPSHOT_STALE'
  | 'MISSING_CATALOG_ITEM'
  | 'SERVICES_NOT_SUPPORTED'
  | 'INSUFFICIENT_SHADOW_STOCK'
  | 'MISSING_DUE_CUSTOMER'
  | 'INVOICE_UNAVAILABLE'
  | 'INVALID_AMOUNT'
  | 'PAYMENT_TOTAL_CHANGED'
  /** The lease predates offline documents: the device must be enabled again online before it issues. */
  | 'SELLER_PROFILE_UNAVAILABLE'
  /** The sale cannot be issued as a GST document (the server's Invoice.* code says why). */
  | 'DOCUMENT_UNAVAILABLE'
  /** The selected customer is not in the offline snapshot, so the device cannot print their particulars. */
  | 'CUSTOMER_UNAVAILABLE'
  /**
   * A quantity needs more decimals than the snapshot's unit allows: a batch from a snapshot taken before units sells
   * whole units only until the snapshot is refreshed online.
   */
  | 'QUANTITY_PRECISION_EXCEEDED'
  | 'GST_REVIEW_REQUIRED'
  | 'GST_SNAPSHOT_REFRESH_REQUIRED';

export type OfflineFinalizeResult =
  | {
      readonly ok: true;
      readonly payload: OfflineQueuedSalePayload;
      readonly remainingInvoiceCount: number;
    }
  | {
      readonly ok: false;
      readonly reason: OfflineFinalizeFailureReason;
      readonly errorCode?: string;
      /** With `OFFLINE_PERMIT_EXPIRED`: the verified, in-scope signed deadline to reconnect by. */
      readonly reconnectBy?: string;
    };

export type FinalizeFailure = Extract<OfflineFinalizeResult, { ok: false }>;
