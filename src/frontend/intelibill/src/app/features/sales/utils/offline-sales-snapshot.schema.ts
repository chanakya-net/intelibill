import type { GstSupplyClass } from '../../../shared/gst/gst-supply-class';
import { isExpiryPolicy, type ExpiryPolicy } from '../../expiry/services/expiry.models';
import type { InvoiceSellerProfile } from '../services/sale.models';

export interface OfflineSalesSnapshotMetadata {
  readonly snapshotId: string;
  readonly shopId: string;
  readonly schemaVersion: number;
  readonly startedAt: string;
  readonly businessTimeZoneId?: string;
  readonly catalogVersion?: number;
  readonly taxProfileRevision?: number;
  readonly gstConversionRevision?: number | null;
}

export type OfflineSalesSnapshotAttemptStatus = 'incomplete' | 'complete' | 'failed';

export interface OfflineSalesSnapshotAttemptRecord {
  readonly snapshotId: string;
  readonly shopId: string;
  readonly schemaVersion: number;
  readonly startedAt: string;
  readonly businessTimeZoneId?: string;
  readonly catalogVersion?: number;
  readonly taxProfileRevision?: number;
  readonly gstConversionRevision?: number | null;
  readonly completedAt?: string;
  readonly status: OfflineSalesSnapshotAttemptStatus;
  readonly errorCode?: string;
  readonly errorMessage?: string;
  readonly errorTraceId?: string;
}

export interface OfflineSellableBatchSnapshot {
  readonly batchId: string;
  readonly itemId: string;
  readonly itemName: string;
  readonly barcode: string;
  readonly uom: string;
  readonly hsnCode?: string | null;
  readonly batchNumber: string;
  readonly quantity: number;
  readonly costPrice: number;
  readonly mrp: number;
  readonly salesPrice: number;
  readonly taxRatePercent: number;
  readonly taxIncluded: boolean;
  readonly purchaseTaxIncluded: boolean;
  readonly expiryDate?: string | null;
  readonly expiryEvidenceId?: string | null;
  readonly effectivePolicy?: ExpiryPolicy | null;
  readonly physicalQuantity?: number | null;
  readonly quarantinedQuantity?: number | null;
  readonly availableQuantity?: number | null;
  readonly expiryCapturedAt?: string | null;
  readonly expiryEvidenceExpiresAt?: string | null;
  readonly batchVersion?: number | null;
  readonly manufacturingDate?: string | null;
  /**
   * Decimal places a quantity of the item may carry. Absent from snapshots taken before units: such a batch sells
   * whole units only until the snapshot is refreshed.
   */
  readonly quantityScale?: number;
  /** Unit code its documents print (UQC); absent from snapshots taken before units, which print NOS. */
  readonly documentUnit?: string;
  readonly supplyClass?: GstSupplyClass;
  readonly requiresSalesGstReview?: boolean;
}

export interface OfflineCustomerLiteSnapshot {
  readonly customerId: string;
  readonly name: string;
  readonly phoneNumber: string;
  /** Buyer particulars an issued document carries; absent from snapshots taken before schema version 3. */
  readonly gstin?: string | null;
  readonly stateCode?: string | null;
  readonly address?: string | null;
}

export interface OfflineDiscountRuleSnapshot {
  readonly ruleId: string;
  readonly ruleType: string;
  readonly name: string;
  readonly description?: string | null;
  readonly inventoryBatchId?: string | null;
  readonly percentage: number;
  readonly thresholdAmount?: number | null;
  readonly startsAt?: string | null;
  readonly endsAt?: string | null;
  readonly belowCostConfirmed: boolean;
}

export interface OfflineActiveLeaseSnapshot {
  readonly leaseId: string;
  readonly invoiceSequenceId: string;
  readonly deviceId: string;
  readonly fiscalYearStart: number;
  readonly prefix: string;
  readonly rangeStart: number;
  readonly rangeEnd: number;
  readonly nextNumber: number;
  readonly numberPadding: number;
  readonly reservedAt: string;
  readonly expiresAt: string;
  readonly sellerProfile?: InvoiceSellerProfile | null;
  readonly taxProfileRevision?: number | null;
  readonly gstConversionRevision?: number | null;
}

export interface OfflineUsableSnapshotInfo {
  readonly snapshotId: string;
  readonly completedAt: string;
  readonly schemaVersion?: number;
  readonly businessTimeZoneId?: string;
  readonly catalogVersion?: number;
  readonly taxProfileRevision?: number;
  readonly gstConversionRevision?: number | null;
}

export interface OfflineSalesSnapshotShopPointerRecord {
  readonly shopId: string;
  readonly usableSnapshotId?: string;
  readonly stale?: boolean;
  readonly usableCompletedAt?: string;
  readonly lastAttemptSnapshotId?: string;
  readonly lastAttemptStartedAt?: string;
  readonly lastAttemptStatus?: OfflineSalesSnapshotAttemptStatus;
}

export interface OfflineSalesSnapshotScopedRecord<T> {
  readonly key: string;
  readonly snapshotId: string;
  readonly shopId: string;
  readonly entityId: string;
  readonly entity: T;
  readonly writtenAt: string;
}

export interface OfflineSellableServiceSnapshot {
  readonly serviceId: string;
  readonly code: string;
  readonly name: string;
  readonly price: number;
  readonly taxRatePercent: number;
  readonly taxIncluded: boolean;
  readonly hsnCode?: string | null;
  readonly supplyClass?: GstSupplyClass;
  readonly requiresSalesGstReview?: boolean;
}

export const OFFLINE_SALES_SNAPSHOT_DATABASE_NAME = 'intelibill-offline-sales-snapshot';
export const OFFLINE_SALES_SNAPSHOT_DATABASE_VERSION = 2;
export const OFFLINE_SALES_SNAPSHOT_ATTEMPTS_STORE = 'snapshot-attempts';
export const OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE = 'shop-pointers';
export const OFFLINE_SALES_SNAPSHOT_BATCHES_STORE = 'batches';
export const OFFLINE_SALES_SNAPSHOT_CUSTOMERS_STORE = 'customers';
export const OFFLINE_SALES_SNAPSHOT_DISCOUNT_RULES_STORE = 'discount-rules';
export const OFFLINE_SALES_SNAPSHOT_ACTIVE_LEASES_STORE = 'active-leases';
export const OFFLINE_SALES_SNAPSHOT_SERVICES_STORE = 'services';

export const OFFLINE_SALES_SNAPSHOT_STORE_CONFIGS = [
  { name: OFFLINE_SALES_SNAPSHOT_ATTEMPTS_STORE, keyPath: 'snapshotId' },
  { name: OFFLINE_SALES_SNAPSHOT_SHOP_POINTERS_STORE, keyPath: 'shopId' },
  { name: OFFLINE_SALES_SNAPSHOT_BATCHES_STORE, keyPath: 'key' },
  { name: OFFLINE_SALES_SNAPSHOT_CUSTOMERS_STORE, keyPath: 'key' },
  { name: OFFLINE_SALES_SNAPSHOT_DISCOUNT_RULES_STORE, keyPath: 'key' },
  { name: OFFLINE_SALES_SNAPSHOT_ACTIVE_LEASES_STORE, keyPath: 'key' },
  { name: OFFLINE_SALES_SNAPSHOT_SERVICES_STORE, keyPath: 'key' },
] as const;

export const OFFLINE_SALES_SNAPSHOT_ATTEMPT_STATUSES = ['incomplete', 'complete', 'failed'] as const;

function isObjectRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null;
}

function isString(value: unknown): value is string {
  return typeof value === 'string';
}

function isNonEmptyString(value: unknown): value is string {
  return isString(value) && value.trim().length > 0;
}

function hasStatus(value: unknown, statuses: readonly string[]): value is string {
  return isString(value) && statuses.includes(value);
}

export function isOfflineSalesSnapshotMetadata(value: unknown): value is OfflineSalesSnapshotMetadata {
  if (!isObjectRecord(value)) return false;
  return (
    isNonEmptyString(value['snapshotId']) &&
    isNonEmptyString(value['shopId']) &&
    [1, 2, 3, 4].includes(value['schemaVersion'] as number) &&
    (value['schemaVersion'] !== 4 ||
      (isValidShopZone(value['businessTimeZoneId']) &&
        Number.isSafeInteger(value['catalogVersion']) &&
        (value['catalogVersion'] as number) > 0)) &&
    isString(value['startedAt'])
  );
}

export function isOfflineSalesSnapshotAttemptStatus(value: unknown): value is OfflineSalesSnapshotAttemptStatus {
  return hasStatus(value, OFFLINE_SALES_SNAPSHOT_ATTEMPT_STATUSES);
}

export function isOfflineSalesSnapshotAttemptRecord(value: unknown): value is OfflineSalesSnapshotAttemptRecord {
  if (!isObjectRecord(value)) return false;
  return isOfflineSalesSnapshotMetadata(value)
    && isOfflineSalesSnapshotAttemptStatus(value['status'])
    && isString(value['snapshotId'])
    && isString(value['shopId']);
}

export function isOfflineSalesSnapshotShopPointerRecord(
  value: unknown,
): value is OfflineSalesSnapshotShopPointerRecord {
  return isObjectRecord(value) && isNonEmptyString(value['shopId']);
}

export function configureOfflineSalesSnapshotSchema(database: IDBDatabase): void {
  for (const store of OFFLINE_SALES_SNAPSHOT_STORE_CONFIGS) {
    if (!database.objectStoreNames.contains(store.name)) {
      database.createObjectStore(store.name, { keyPath: store.keyPath });
    }
  }
}

export function isValidShopZone(value: unknown): value is string {
  if (typeof value !== 'string' || !value) return false;
  try {
    new Intl.DateTimeFormat('en', { timeZone: value }).format();
    return true;
  } catch {
    return false;
  }
}
type ExpiryAuthority = OfflineSellableBatchSnapshot & {
  readonly expiryEvidenceId: string;
  readonly effectivePolicy: ExpiryPolicy;
  readonly physicalQuantity: number;
  readonly quarantinedQuantity: number;
  readonly availableQuantity: number;
  readonly batchVersion: number;
  readonly expiryCapturedAt: string;
  readonly expiryEvidenceExpiresAt: string;
};

/** Only complete authority may be used for a newly issued invoice. Legacy rows remain readable. */
export function hasOfflineExpiryAuthority(
  batch: OfflineSellableBatchSnapshot,
  catalogVersion: number,
): batch is ExpiryAuthority {
  return Object.hasOwn(batch, 'expiryDate') && Object.hasOwn(batch, 'manufacturingDate')
    && isNullableDateOnly(batch.expiryDate) && isNullableDateOnly(batch.manufacturingDate)
    && !!batch.expiryEvidenceId && isExpiryPolicy(batch.effectivePolicy) && batch.effectivePolicy.version <= catalogVersion
    && hasConsistentStock(batch) && hasOrderedExpiryEvidence(batch);
}

function finiteQuantity(value: unknown): value is number {
  return Number.isFinite(value);
}

function hasConsistentStock(batch: OfflineSellableBatchSnapshot): boolean {
  const { physicalQuantity, quarantinedQuantity, availableQuantity, batchVersion } = batch;
  return finiteQuantity(physicalQuantity) && finiteQuantity(quarantinedQuantity) && finiteQuantity(availableQuantity)
    && physicalQuantity >= 0 && quarantinedQuantity >= 0 && quarantinedQuantity <= physicalQuantity
    && availableQuantity >= 0 && availableQuantity <= physicalQuantity - quarantinedQuantity + 0.0000001
    && typeof batchVersion === 'number' && Number.isInteger(batchVersion) && batchVersion > 0;
}

function hasOrderedExpiryEvidence(batch: OfflineSellableBatchSnapshot): boolean {
  const captured = Date.parse(batch.expiryCapturedAt ?? '');
  const expires = Date.parse(batch.expiryEvidenceExpiresAt ?? '');
  return Number.isFinite(captured) && Number.isFinite(expires) && captured < expires;
}

/** Captured DateOnly facts must distinguish known undated from an omitted/invalid wire field. */
function isNullableDateOnly(value: unknown): boolean {
  if (value === null) return true;
  if (typeof value !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return false;
  const [year, month, day] = value.split('-').map(Number);
  if (year < 1) return false;
  const date = new Date(`${value}T00:00:00Z`);
  return Number.isFinite(date.getTime()) && date.getUTCFullYear() === year &&
    date.getUTCMonth() + 1 === month && date.getUTCDate() === day;
}
