import { TestBed } from '@angular/core/testing';
import { Observable, of, Subject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';

import { ShopContextService } from '../../../app/core/context/shop-context.service';
import { NewSalePageComponent } from '../../../app/features/sales/pages/new-sale-page.component';
import type { SellableGoodsDto } from '../../../app/features/sales/services/sale.models';
import { setupNewSalePageTestBed } from './test-helpers';

const rice: SellableGoodsDto = {
  kind: 'Goods',
  inventoryBatchId: 'batch-1',
  barcode: 'RICE',
  itemName: 'Rice',
  batchNumber: 'B-01',
  quantity: 10,
  salesPrice: 50,
  mrp: 60,
  taxRatePercent: 18,
  taxIncluded: true,
  expiryDate: null,
  hsnCode: null,
  uom: 'kg',
  quantityScale: 3,
  documentUnit: 'KGS',
};
const wheat = { ...rice, barcode: 'WHEAT', itemName: 'Wheat', inventoryBatchId: 'batch-2' };

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('new-sale-page: batch search bar', () => {
  let deps: ReturnType<typeof setupNewSalePageTestBed>['deps'];

  beforeEach(() => {
    deps = setupNewSalePageTestBed().deps;
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('updates search term via input event', () => {
    const fixture = TestBed.createComponent(NewSalePageComponent);
    const component = fixture.componentInstance;
    const vm = component.vm;

    component.onBatchSearchTermChanged('oreo');
    expect(vm.searchInput()).toBe('oreo');
  });

  it('shows batch picker when multiple batches returned', () => {
    deps.saleService.getSellables.mockReturnValueOnce(of([rice, wheat]));

    const fixture = TestBed.createComponent(NewSalePageComponent);
    const component = fixture.componentInstance;
    const vm = component.vm;

    vm.searchInput.set('b');
    void vm.onBarcodeSearch();

    expect(vm.showBatchPicker()).toBe(true);
    expect(vm.availableBatches().length).toBe(2);
  });

  it('builds suggestions from unified sellables, including services', () => {
    deps.saleService.getSellables.mockReturnValueOnce(
      of([
        {
          kind: 'Goods',
          inventoryBatchId: 'batch-1',
          barcode: 'A',
          itemName: 'Oreo',
          batchNumber: 'B-01',
          quantity: 10,
          salesPrice: 50,
          mrp: 60,
          taxRatePercent: 18,
          taxIncluded: true,
          expiryDate: null,
          hsnCode: null,
        },
        {
          kind: 'Service',
          serviceId: 'svc-1',
          code: 'S-001',
          name: 'Bike wash',
          description: null,
          price: 100,
          hsnCode: null,
          taxRatePercent: 0,
          taxIncluded: false,
        },
      ])
    );

    const fixture = TestBed.createComponent(NewSalePageComponent);
    const component = fixture.componentInstance;
    const vm = component.vm;

    component.onBatchSearchSuggestionFilter('wa');

    expect(deps.saleService.getSellables).toHaveBeenCalledWith('wa');
    expect(vm.searchSuggestions()).toEqual(['Oreo', 'A', 'Bike wash', 'S-001']);
  });

  it('ignores stale sellables responses when a newer query is in flight', () => {
    let firstNext: ((value: unknown) => void) | undefined;
    let secondNext: ((value: unknown) => void) | undefined;

    deps.saleService.getSellables
      .mockReturnValueOnce(
        new Observable((subscriber) => {
          firstNext = subscriber.next.bind(subscriber);
          return () => undefined;
        })
      )
      .mockReturnValueOnce(
        new Observable((subscriber) => {
          secondNext = subscriber.next.bind(subscriber);
          return () => undefined;
        })
      );

    const fixture = TestBed.createComponent(NewSalePageComponent);
    const component = fixture.componentInstance;
    const vm = component.vm;

    component.onBatchSearchSuggestionFilter('o');
    component.onBatchSearchSuggestionFilter('or');

    if (secondNext) {
      secondNext([
        {
          kind: 'Goods',
          inventoryBatchId: 'batch-2',
          barcode: 'OR2',
          itemName: 'Oreo 2',
          batchNumber: 'B-02',
          quantity: 10,
          salesPrice: 50,
          mrp: 60,
          taxRatePercent: 18,
          taxIncluded: true,
          expiryDate: null,
          hsnCode: null,
        },
      ]);
    }

    if (firstNext) {
      firstNext([
        {
          kind: 'Goods',
          inventoryBatchId: 'batch-1',
          barcode: 'OLD',
          itemName: 'Old Oreo',
          batchNumber: 'B-01',
          quantity: 10,
          salesPrice: 50,
          mrp: 60,
          taxRatePercent: 18,
          taxIncluded: true,
          expiryDate: null,
          hsnCode: null,
        },
      ]);
    }

    expect(vm.searchSuggestions()).toEqual(['Oreo 2', 'OR2']);
  });
});

function setup() {
  const { deps } = setupNewSalePageTestBed();
  const fixture = TestBed.createComponent(NewSalePageComponent);
  fixture.detectChanges();
  return { fixture, network: deps.networkStatus, page: fixture.componentInstance.vm, getSellables: deps.saleService.getSellables };
}

function scanTwice() {
  const older = new Subject<SellableGoodsDto[]>();
  const newer = new Subject<SellableGoodsDto[]>();
  const { page, fixture, network, getSellables } = setup();
  getSellables.mockReturnValueOnce(older).mockReturnValueOnce(newer);
  page.onBatchSearchRequested('RICE');
  page.onScannedBarcode({ value: 'WHEAT', engine: 'native', format: 'code_128' });
  return { page, fixture, network, older, newer };
}

describe('new sale overlapping searches', () => {
  afterEach(() => TestBed.resetTestingModule());

  it('adds both single matches once even when the second scan finishes first', () => {
    const { older, newer, page } = scanTwice();
    newer.next([wheat]);
    expect(page.isSearchingBatches()).toBe(true);
    older.next([rice]);
    older.next([rice]);

    expect(page.isSearchingBatches()).toBe(false);
    expect(page.cart().map(item => item.barcode).sort()).toEqual(['RICE', 'WHEAT']);
    expect(page.cart().map(item => item.quantity)).toEqual([1, 1]);
  });

  it('adds a submitted item without clearing a later edit or showing an old picker', () => {
    const { older, newer, page } = scanTwice();
    page.onBatchSearchTermChanged('MIL');
    older.next([rice]);
    newer.next([wheat, { ...wheat, inventoryBatchId: 'batch-3' }]);

    expect(page.cart().map(item => item.barcode)).toEqual(['RICE']);
    expect(page.searchInput()).toBe('MIL');
    expect(page.showBatchPicker()).toBe(false);
  });

  it('cancels obsolete suggestions and ignores a late scan error during a newer search', () => {
    const { page, getSellables } = setup();
    const suggestions = new Subject<SellableGoodsDto[]>();
    const scan = new Subject<SellableGoodsDto[]>();
    getSellables.mockReturnValueOnce(suggestions).mockReturnValueOnce(scan);
    page.onBatchSearchSuggestions('RI');
    page.onBatchSearchRequested('RICE');
    expect(suggestions.observed).toBe(false);
    page.onBatchSearchTermChanged('WH');
    scan.error(new Error('stale'));
    expect(page.batchSearchError()).toBe('');
    expect(page.isSearchingBatches()).toBe(false);
  });

  it('preserves the current picker when a blocked lot arrives late', () => {
    const { older, newer, page } = scanTwice();
    newer.next([wheat, { ...wheat, inventoryBatchId: 'batch-3' }]);
    older.next([{ ...rice, availableQuantity: 0 }]);

    expect(page.showBatchPicker()).toBe(true);
    expect(page.availableBatches().map(batch => batch.barcode)).toEqual(['WHEAT', 'WHEAT']);
    expect(page.cart()).toHaveLength(0);
  });

  it.each(['leave', 'clear', 'offline', 'shop change'])('cancels outstanding scans on %s', (event) => {
    const { older, newer, page, fixture, network } = scanTwice();
    switch (event) {
      case 'leave':
        fixture.destroy();
        break;
      case 'clear':
        page.onClearCart();
        break;
      case 'offline':
        network.canReachApi.set(false);
        fixture.detectChanges();
        break;
      case 'shop change':
        TestBed.inject(ShopContextService).transition({ userId: 'owner-1', shopId: 'shop-2' }, 'scope', () => {});
        break;
    }
    expect(older.observed).toBe(false);
    expect(newer.observed).toBe(false);
    expect(page.isSearchingBatches()).toBe(false);
    older.next([rice]);
    newer.next([wheat]);
    expect(page.cart()).toHaveLength(0);
  });
});
