import type {
  OfflineSalesSnapshotIndexedDbService,
  OfflineSellableBatchSnapshot,
  OfflineSellableServiceSnapshot,
} from '../../../core/storage/offline-sales-snapshot-indexeddb.service';
import type { CartItem } from './sale-cart-state.service';
import type { ServiceCartLine } from './sale.models';
import type { OfflineSalePricingLineInput } from './offline-sale-core.types';

export type OfflineSaleSelection = Pick<
  OfflineSalePricingLineInput,
  'clientLineId' | 'inventoryBatchId' | 'quantity' | 'itemDiscount' | 'lineType' | 'serviceId'
>;

export async function readOfflineSaleCatalog(
  snapshotDb: OfflineSalesSnapshotIndexedDbService,
  shopId: string,
) {
  const [batches, services, rules] = await Promise.all([
    snapshotDb.getUsableBatches(shopId),
    snapshotDb.getUsableServices(shopId),
    snapshotDb.getUsableDiscountRules(shopId),
  ]);
  return {
    batches: new Map(batches.map(batch => [batch.batchId, batch])),
    services: new Map(services.map(service => [service.serviceId, service])),
    rules,
  };
}

export type OfflineSaleCatalog = Awaited<ReturnType<typeof readOfflineSaleCatalog>>;

export function offlinePricingLine(
  selection: OfflineSaleSelection,
  catalog: OfflineSaleCatalog,
): OfflineSalePricingLineInput | null {
  if (selection.lineType === 'service') {
    const service = catalog.services.get(selection.serviceId ?? '');
    return service ? servicePricingLine(selection, service) : null;
  }

  const batch = catalog.batches.get(selection.inventoryBatchId);
  return batch ? batchPricingLine(selection, batch) : null;
}

function servicePricingLine(
  selection: OfflineSaleSelection,
  service: OfflineSellableServiceSnapshot,
): OfflineSalePricingLineInput {
  return {
    ...selection,
    inventoryBatchId: service.serviceId,
    itemId: service.serviceId,
    barcode: service.code ?? service.serviceId,
    itemName: service.name,
    batchNumber: '',
    salesPrice: service.price,
    mrp: 0,
    costPrice: 0,
    taxRatePercent: service.taxRatePercent,
    taxIncluded: service.taxIncluded,
    hsnCode: service.hsnCode ?? null,
  };
}

function batchPricingLine(
  selection: OfflineSaleSelection,
  batch: OfflineSellableBatchSnapshot,
): OfflineSalePricingLineInput {
  return {
    ...selection,
    itemId: batch.itemId,
    barcode: batch.barcode,
    itemName: batch.itemName,
    batchNumber: batch.batchNumber,
    salesPrice: batch.salesPrice,
    mrp: batch.mrp,
    costPrice: batch.costPrice,
    taxRatePercent: batch.taxRatePercent,
    taxIncluded: batch.taxIncluded,
    hsnCode: batch.hsnCode ?? null,
  };
}

export function offlineSaleSelections(
  goods: readonly CartItem[],
  services: readonly ServiceCartLine[],
): readonly OfflineSaleSelection[] {
  return [
    ...goods.map<OfflineSaleSelection>(item => ({
      clientLineId: item.clientLineKey,
      inventoryBatchId: item.inventoryBatchId,
      quantity: item.quantity,
      itemDiscount: { type: item.itemDiscountType as 0 | 1 | 2, value: item.itemDiscountValue },
    })),
    ...services.map<OfflineSaleSelection>(item => ({
      clientLineId: item.clientLineKey,
      inventoryBatchId: item.serviceId,
      quantity: item.quantity,
      itemDiscount: { type: 0, value: 0 },
      lineType: 'service',
      serviceId: item.serviceId,
    })),
  ];
}
