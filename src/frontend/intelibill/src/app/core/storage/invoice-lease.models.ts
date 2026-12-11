import type { InvoiceLeaseLicenceEvidenceDto, InvoiceSellerProfile } from '../../features/sales/services/sale.models';
import type { StoredOfflineLicencePermit } from '../../features/sales/utils/offline-licence-permit';

export interface InvoiceLeaseSnapshot {
  readonly leaseId: string;
  readonly shopId: string;
  readonly deviceId: string;
  readonly fiscalYear: string;
  readonly prefix: string;
  readonly numberPadding: number;
  readonly rangeStart: number;
  readonly rangeEnd: number;
  readonly nextNumber: number;
  readonly remainingCount: number;
  readonly reservedAt: string;
  readonly expiresAt: string;
  /**
   * The seller identity the server froze on this lease; offline documents are issued under it. Absent from leases
   * stored before documents were issued offline, which cannot issue until the device is enabled again.
   */
  readonly sellerProfile?: InvoiceSellerProfile | null;
  /** Versioned reference to the server-side grant frozen when this lease was reserved. */
  readonly licenceEvidence?: InvoiceLeaseLicenceEvidenceDto | null;
  /** Latest verified offline licence permit bound to this lease. */
  readonly offlinePermit?: StoredOfflineLicencePermit | null;
}

export interface InvoiceLeaseConsumptionResult {
  readonly invoiceNumber: string;
  readonly lease: InvoiceLeaseSnapshot;
  readonly remainingCount: number;
}

/** The exact stored authority a number may be taken under; anything else in the record refuses the allocation. */
export interface InvoiceNumberGuard {
  readonly leaseId: string;
  readonly nextNumber: number;
  readonly signedPermit: string;
  readonly clientSaleId: string;
}

/** A number taken for one sale and not yet settled by a durable queue row. */
export interface InvoiceNumberClaim {
  readonly leaseId: string;
  readonly number: number;
  readonly clientSaleId: string;
}

export interface InvoiceLeaseRecord {
  readonly key: string;
  readonly shopId: string;
  readonly deviceId: string;
  readonly fiscalYear: string;
  readonly lease: InvoiceLeaseSnapshot;
  readonly updatedAt: string;
  readonly replacementFiscalYear?: string;
  /** Present from allocation until the sale's queue row is durable or the number is given back. */
  readonly claim?: InvoiceNumberClaim | null;
}
