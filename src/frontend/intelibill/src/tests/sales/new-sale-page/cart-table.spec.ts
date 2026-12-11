import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';

import { NewSalePageComponent } from '../../../app/features/sales/pages/new-sale-page.component';
import { setupNewSalePageTestBed } from './test-helpers';

const line = {
  clientLineKey: 'clk-1',
  barcode: 'A',
  itemName: 'Item',
  batchNumber: 'B-01',
  inventoryBatchId: 'batch-1',
  quantity: 1,
  availableQuantity: 10,
  salesPrice: 50,
  mrp: 60,
  taxRatePercent: 18,
  taxIncluded: true,
  costPrice: 0,
  itemDiscountType: 0 as const,
  itemDiscountValue: 0,
  hsnCode: null,
  uom: 'PCS',
  quantityScale: 0,
  documentUnit: 'NOS',
};

describe('new-sale-page: cart table', () => {
  let setup: ReturnType<typeof setupNewSalePageTestBed>;
  beforeEach(() => {
    setup = setupNewSalePageTestBed();
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('toggles per-line discount editor state', () => {
    const fixture = TestBed.createComponent(NewSalePageComponent);
    fixture.detectChanges();
    const vm = fixture.componentInstance.vm;

    vm.cart.set([line]);

    vm.onCartTableLineDiscountEditorToggled('clk-1');
    expect(vm.openLineDiscountEditorByKey()['clk-1']).toBe(true);

    vm.onCartTableLineDiscountEditorToggled('clk-1');
    expect(vm.openLineDiscountEditorByKey()['clk-1']).toBe(false);
  });

  it('allows checkout of a restored cart with obsolete GST overrides only in online NoGst mode', () => {
    const fixture = TestBed.createComponent(NewSalePageComponent);
    fixture.detectChanges();
    const vm = fixture.componentInstance.vm;
    vm.cart.set([{ ...line, taxRatePercent: 101, taxIncluded: false, hsnCode: 'old-code' }]);
    vm.onCartTableLineDiscountEditorToggled('clk-1');
    fixture.detectChanges();

    expect(vm.getBlockingCartValidationErrorKey(vm.cart())).toBe('sales.newSale.overrides.fixErrors');
    setup.salesGstMode.set('NoGst');
    fixture.detectChanges();

    expect(vm.getBlockingCartValidationErrorKey(vm.cart())).toBeNull();
    expect(vm.getUnitFinalPriceFn(vm.cart()[0])).toBe(50);
    expect(fixture.nativeElement.querySelector('input[id$="-tax"]')).toBeNull();

    setup.deps.networkStatus.canReachApi.set(false);
    expect(vm.getBlockingCartValidationErrorKey(vm.cart())).toBe('sales.newSale.overrides.fixErrors');
  });
});
