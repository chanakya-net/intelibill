import type { SellabilityDecision } from '../../expiry/services/expiry.models';
import { evaluateExpiry } from '../../expiry/services/expiry-policy-evaluator';
import { hasOfflineExpiryAuthority } from '../utils/offline-sales-snapshot.schema';
import type {
  OfflineSellableBatchSnapshot,
  OfflineSellableServiceSnapshot,
} from '../../../core/storage/offline-sales-snapshot-indexeddb.service';
import type { CartItem } from './sale-cart-state.service';
import type { AvailableBatchDto } from '../../inventory/services/inventory.models';
import { OfflineSalePreviewError } from './offline-sale-state.models';

/** Expired authority needs a catalog refresh even when its captured policy would allow the lot. */
function offlineSellability(
  decision: SellabilityDecision,
  evidenceExpiresAt: string,
): SellabilityDecision {
  if (Date.now() > Date.parse(evidenceExpiresAt)) {
    return {
      ...decision,
      allowed: false,
      availableQuantity: 0,
      reasonCode: 'Expiry.OfflineRefreshRequired',
      warning: false,
      requiresApproval: false,
    };
  }
  return decision.requiresApproval
    ? { ...decision, allowed: false, availableQuantity: 0 }
    : decision;
}

export function matchingOfflineSellables(
  catalog: readonly OfflineSellableBatchSnapshot[],
  services: readonly OfflineSellableServiceSnapshot[],
  q: string,
  catalogVersion: number,
  businessDate: string,
): AvailableBatchDto[] {
  const matchedBatches = catalog.filter(
    (b) => b.itemName.toLowerCase().includes(q) || b.barcode.toLowerCase().startsWith(q),
  );
  const matchedServices = services.filter(
    (s) => s.name.toLowerCase().includes(q) || (s.code ?? '').toLowerCase().startsWith(q),
  );

  const batchResults: AvailableBatchDto[] = matchedBatches
    .filter((b) => hasOfflineExpiryAuthority(b, catalogVersion))
    .map((b) => {
      const decision = evaluateExpiry(
        {
          batchId: b.batchId,
          itemId: b.itemId,
          expiryDate: b.expiryDate,
          manufacturingDate: b.manufacturingDate,
          physicalQuantity: b.physicalQuantity,
          quarantinedQuantity: b.quarantinedQuantity,
          batchVersion: b.batchVersion,
          itemActive: true,
          isVoided: false,
        },
        b.effectivePolicy,
        catalogVersion,
        businessDate,
      );
      const sellability = offlineSellability(decision, b.expiryEvidenceExpiresAt);
      return {
        sellability,
        availableQuantity: sellability.availableQuantity,
        quarantinedQuantity: b.quarantinedQuantity,
        version: b.batchVersion,
        barcode: b.barcode,
        itemName: b.itemName,
        batchNumber: b.batchNumber,
        inventoryBatchId: b.batchId,
        quantity: b.physicalQuantity,
        costPrice: b.costPrice,
        salesPrice: b.salesPrice,
        mrp: b.mrp,
        taxRatePercent: b.taxRatePercent,
        taxIncluded: b.taxIncluded,
        purchaseTaxIncluded: b.purchaseTaxIncluded,
        hsnCode: b.hsnCode ?? null,
        expiryDate: b.expiryDate ?? null,
        lineType: 'goods',
        uom: b.uom ?? '',
        // A snapshot taken before units carries no precision: whole units, printed NOS, until it is refreshed.
        quantityScale: b.quantityScale ?? 0,
        documentUnit: b.documentUnit ?? 'NOS',
      };
    });

  const serviceResults: AvailableBatchDto[] = matchedServices.map((s) => ({
    barcode: s.code ?? s.serviceId,
    itemName: s.name,
    batchNumber: '',
    inventoryBatchId: s.serviceId,
    quantity: Number.MAX_SAFE_INTEGER,
    costPrice: 0,
    salesPrice: s.price,
    mrp: 0,
    taxRatePercent: s.taxRatePercent,
    taxIncluded: s.taxIncluded,
    hsnCode: s.hsnCode ?? null,
    expiryDate: null,
    lineType: 'service',
    serviceId: s.serviceId,
  }));

  return [...batchResults, ...serviceResults];
}

export function previewExpiry(
  line: CartItem,
  batch: OfflineSellableBatchSnapshot | undefined,
  catalogVersion: number,
  businessDate: string,
) {
  if (!batch || !hasOfflineExpiryAuthority(batch, catalogVersion)) throw new OfflineSalePreviewError('expiry.offline.refresh');
  const decision = evaluateExpiry({
    batchId: batch.batchId,
    itemId: batch.itemId,
    expiryDate: batch.expiryDate,
    manufacturingDate: batch.manufacturingDate,
    physicalQuantity: batch.physicalQuantity,
    quarantinedQuantity: batch.quarantinedQuantity,
    batchVersion: batch.batchVersion,
    itemActive: true,
    isVoided: false,
  }, batch.effectivePolicy, catalogVersion, businessDate);
  return {
    itemId: batch.itemId,
    inventoryBatchId: batch.batchId,
    quantity: line.quantity,
    batchVersion: batch.batchVersion,
    decision: offlineSellability(decision, batch.expiryEvidenceExpiresAt),
  };
}
