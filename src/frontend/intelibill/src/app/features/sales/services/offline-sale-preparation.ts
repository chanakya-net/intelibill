import type {
  OfflineSellableBatchSnapshot,
  OfflineUsableSnapshotInfo,
} from '../../../core/storage/offline-sales-snapshot-indexeddb.service';
import { fitsQuantityScale, normalizeQuantity } from '../../../shared/quantity/quantity-input';
import { QUANTITY_SCALE_MAX } from '../../../shared/quantity/quantity-units';
import type { OfflineExpiryLineEvidence } from '../../expiry/services/expiry.models';
import { evaluateExpiry, shopBusinessDate } from '../../expiry/services/expiry-policy-evaluator';
import { hasOfflineExpiryAuthority } from '../utils/offline-sales-snapshot.schema';
import { offlinePricingLine, type OfflineSaleCatalog } from './offline-sale-catalog';
import type { FinalizeFailure, OfflineFinalizeRequest } from './offline-sale-finalization.types';
import { calculateOfflineFrozenSale, type OfflineSalesGstMode } from './offline-sale-pricing-calculator';
import type { OfflineSalesShadowStockIndexedDbService } from './offline-sales-shadow-stock-indexeddb.service';

interface PreparedInventory {
  readonly ok: true;
  readonly businessDate: string;
  readonly expiryProofs: ReadonlyMap<string, OfflineExpiryLineEvidence>;
  readonly requestedByBatch: ReadonlyMap<string, number>;
}

// eslint-disable-next-line complexity -- Keep stock, expiry and quantity checks in first-refusal order.
export async function prepareInventory(
  request: OfflineFinalizeRequest,
  snapshot: OfflineUsableSnapshotInfo,
  catalog: OfflineSaleCatalog,
  shadow: OfflineSalesShadowStockIndexedDbService,
): Promise<PreparedInventory | FinalizeFailure> {
  const { pricingInput, shopId, deviceId } = request;
  const { businessTimeZoneId, catalogVersion } = snapshot;
  if (!businessTimeZoneId || !catalogVersion) return { ok: false, reason: 'EXPIRY_REFRESH_REQUIRED' };
  const businessDate = shopBusinessDate(pricingInput.soldAt, businessTimeZoneId);
  const expiryProofs = new Map<string, OfflineExpiryLineEvidence>();
  const requestedByBatch = new Map<string, number>();

  const convertedShop = snapshot.gstConversionRevision != null;
  for (const line of pricingInput.lines) {
    if (line.lineType === 'service') {
      const svc = catalog.services.get(line.serviceId ?? '');
      if (!svc) return { ok: false, reason: 'MISSING_CATALOG_ITEM' };
      if (svc.requiresSalesGstReview) return { ok: false, reason: 'GST_REVIEW_REQUIRED' };
      if (convertedShop && svc.requiresSalesGstReview === undefined) {
        return { ok: false, reason: 'GST_SNAPSHOT_REFRESH_REQUIRED' };
      }
      continue;
    }

    const batch = catalog.batches.get(line.inventoryBatchId);
    if (!batch) return { ok: false, reason: 'MISSING_CATALOG_ITEM' };
    if (batch.requiresSalesGstReview) return { ok: false, reason: 'GST_REVIEW_REQUIRED' };
    if (convertedShop && batch.requiresSalesGstReview === undefined) {
      return { ok: false, reason: 'GST_SNAPSHOT_REFRESH_REQUIRED' };
    }
    const expiry = batchExpiryEvidence(batch, catalogVersion, businessDate, Date.parse(pricingInput.soldAt));
    if ('ok' in expiry) return expiry;
    expiryProofs.set(batch.batchId, expiry);
    if (Number.isFinite(line.quantity) && !fitsQuantityScale(line.quantity, batch.quantityScale ?? 0)) {
      return { ok: false, reason: 'QUANTITY_PRECISION_EXCEEDED' };
    }
    requestedByBatch.set(
      batch.batchId,
      normalizeQuantity((requestedByBatch.get(batch.batchId) ?? 0) + line.quantity, QUANTITY_SCALE_MAX),
    );
  }

  for (const [batchId, quantity] of requestedByBatch) {
    const captured = catalog.batches.get(batchId)?.availableQuantity ?? 0;
    const available = await shadow.getQuantity(shopId, deviceId, batchId);
    if (Math.min(available ?? captured, captured) < quantity) return { ok: false, reason: 'INSUFFICIENT_SHADOW_STOCK' };
  }
  return { ok: true, businessDate, expiryProofs, requestedByBatch };
}

function batchExpiryEvidence(
  batch: OfflineSellableBatchSnapshot,
  catalogVersion: number,
  businessDate: string,
  issueInstant: number,
): OfflineExpiryLineEvidence | FinalizeFailure {
  if (!hasOfflineExpiryAuthority(batch, catalogVersion) ||
    !Number.isFinite(issueInstant) ||
    issueInstant < Date.parse(batch.expiryCapturedAt) ||
    issueInstant > Date.parse(batch.expiryEvidenceExpiresAt)) {
    return { ok: false, reason: 'EXPIRY_REFRESH_REQUIRED' };
  }

  const decision = evaluateExpiry({
    batchId: batch.batchId,
    itemId: batch.itemId,
    expiryDate: batch.expiryDate ?? null,
    manufacturingDate: batch.manufacturingDate,
    physicalQuantity: batch.physicalQuantity,
    quarantinedQuantity: batch.quarantinedQuantity,
    batchVersion: batch.batchVersion,
    itemActive: true,
    isVoided: false,
  }, batch.effectivePolicy, catalogVersion, businessDate);
  if (!decision.allowed) return { ok: false, reason: 'EXPIRY_BLOCKED', errorCode: decision.reasonCode ?? undefined };
  if (decision.requiresApproval) return { ok: false, reason: 'EXPIRY_ONLINE_APPROVAL_REQUIRED' };

  return {
    evidenceId: batch.expiryEvidenceId,
    catalogVersion,
    policyVersion: batch.effectivePolicy.version,
    businessDate,
    expiryDate: batch.expiryDate ?? null,
    decisionCode: decision.reasonCode ?? 'Allowed',
  };
}

export function pricePreparedSale(
  input: OfflineFinalizeRequest['pricingInput'],
  catalog: OfflineSaleCatalog,
  expiryProofs: PreparedInventory['expiryProofs'],
  mode: OfflineSalesGstMode,
) {
  const lines = input.lines.map(selection => {
    const priced = offlinePricingLine(selection, catalog);
    if (!priced) throw new Error('Offline sale preparation requires a captured sellable.');
    return priced;
  });
  const pricing = calculateOfflineFrozenSale({ ...input, lines, rules: catalog.rules }, mode);
  return {
    ...pricing,
    lines: pricing.lines.map(line => {
      if (line.lineType === 'service') {
        return { ...line, supplyClass: catalog.services.get(line.serviceId ?? '')?.supplyClass ?? 'Taxable' };
      }
      const batch = catalog.batches.get(line.inventoryBatchId);
      return {
        ...line,
        documentUnit: batch?.documentUnit ?? 'NOS',
        supplyClass: batch?.supplyClass ?? 'Taxable',
        expiryEvidence: expiryProofs.get(line.inventoryBatchId),
      };
    }),
  };
}
