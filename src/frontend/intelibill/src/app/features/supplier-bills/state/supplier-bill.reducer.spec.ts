import { describe, expect, it } from 'vitest';
import { SupplierBillRead } from './supplier-bill-read.actions';
import { initialSupplierBillState, supplierBillFeature } from './supplier-bill.reducer';

const scope = { userId: 'user', shopId: 'shop', epoch: 2 };
const initial = () => initialSupplierBillState;

describe('supplier bill reads', () => {
  it('ignores an older cursor page after a filter changes', () => {
    const requested = supplierBillFeature.reducer(initial(), SupplierBillRead.load({
      kind: 'list',
      scope,
      requestId: 'old',
      query: { cursor: 'old-cursor' },
    }));
    const newFilter = supplierBillFeature.reducer(requested, SupplierBillRead.load({
      kind: 'list',
      scope,
      requestId: 'current',
      query: { supplierId: 'new-supplier' },
    }));
    const stale = supplierBillFeature.reducer(newFilter, SupplierBillRead.loaded({
      kind: 'list',
      requestId: 'old',
      value: { items: [], nextCursor: 'stale-cursor' },
    }));

    expect(stale).toBe(newFilter);
    expect(stale.list.query).toEqual({ supplierId: 'new-supplier' });
  });
});
