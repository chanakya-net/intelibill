import { describe, expect, it } from 'vitest';

import type { AvailableBatchDto } from '../../inventory/services/inventory.models';
import { batchToGoodsSellable, goodsSellableToBatch } from './sellable-goods.mapper';

function makeBatch(overrides: Partial<AvailableBatchDto> = {}): AvailableBatchDto {
  return {
    inventoryBatchId: 'batch-1',
    barcode: '8901234567890',
    itemName: 'Basmati Rice 1kg',
    batchNumber: 'LOT-01',
    quantity: 12,
    salesPrice: 120,
    mrp: 130,
    taxRatePercent: 5,
    taxIncluded: false,
    expiryDate: '2027-03-31',
    hsnCode: '1006',
    uom: 'PCS',
    quantityScale: 0,
    documentUnit: 'NOS',
    ...overrides,
  };
}

describe('sellable-goods.mapper', () => {
  it('keeps the recorded cost through picker and back', () => {
    const batch = makeBatch({ costPrice: 60 });

    const sellable = batchToGoodsSellable(batch);
    const roundTripped = goodsSellableToBatch(sellable);

    expect(sellable.costPrice).toBe(60);
    expect(roundTripped.costPrice).toBe(60);
  });

  it('keeps an absent costPrice undefined rather than coercing to zero', () => {
    const batch = makeBatch();

    const sellable = batchToGoodsSellable(batch);
    const roundTripped = goodsSellableToBatch(sellable);

    expect(sellable.costPrice).toBeUndefined();
    expect(roundTripped.costPrice).toBeUndefined();
  });
});
