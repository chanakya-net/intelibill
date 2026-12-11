import { TestBed } from '@angular/core/testing';
import { Actions } from '@ngrx/effects';
import type { Action } from '@ngrx/store';
import { Store } from '@ngrx/store';
import type { Observable } from 'rxjs';
import { Subject, defer, firstValueFrom, of, throwError } from 'rxjs';
import { take } from 'rxjs/operators';
import { vi } from 'vitest';

import type { InventoryCatalogQuery, Item } from '../services/inventory.models';
import { InventoryService } from '../services/inventory.service';
import { InventoryActions } from './inventory.actions';
import { InventoryEffects } from './inventory.effects';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('InventoryEffects', () => {
  let actions$: Subject<Action>;
  let effects: InventoryEffects;
  let latestQuery: InventoryCatalogQuery = {
    search: '',
    status: 'all',
    pageNumber: 1,
    pageSize: 20,
  };

  const inventoryService = {
    getItems: vi.fn<InventoryService['getItems']>(),
    addItem: vi.fn<InventoryService['addItem']>(),
    updateItem: vi.fn<InventoryService['updateItem']>(),
  };

  const store = {
    select: vi.fn(() => defer(() => of(latestQuery))),
  };

  beforeEach(() => {
    actions$ = new Subject<Action>();
    latestQuery = {
      search: '',
      status: 'all',
      pageNumber: 1,
      pageSize: 20,
    };
    inventoryService.getItems.mockReset();
    inventoryService.addItem.mockReset();
    inventoryService.updateItem.mockReset();
    store.select.mockImplementation(() => defer(() => of(latestQuery)));

    TestBed.configureTestingModule({
      providers: [
        InventoryEffects,
        { provide: InventoryService, useValue: inventoryService },
        { provide: Store, useValue: store },
        {
          provide: Actions,
          useFactory: (): Observable<Action> => new Actions(actions$),
        },
      ],
    });

    effects = TestBed.inject(InventoryEffects);
  });

  afterEach(() => {
    actions$.complete();
    TestBed.resetTestingModule();
  });

  it('dispatches addItemSucceeded on add success', async () => {
    inventoryService.addItem.mockReturnValue(
      of({
        id: 'item-1',
        name: 'Milk',
        barcode: 'B001',
        description: null,
        uom: 'ltr',
        isActive: true,
        currentStock: 0,
        unitPrice: 0,
        stockValueAtSalesPrice: 0,
        reorderLevel: 0,
        stockStatus: 'critical',
        hsnCode: '0401',
        defaultTaxRatePercent: 5,
        defaultTaxIncluded: false,
        unitCode: null,
        quantityScale: 0,
      })
    );

    const output = firstValueFrom(effects.addItem$.pipe(take(1)));

    actions$.next(
      InventoryActions.addItemRequested({
        payload: {
          name: 'Milk',
          barcode: 'B001',
          description: null,
          uom: 'ltr',
          isActive: true,
          hsnCode: '0401',
          defaultTaxRatePercent: 5,
        },
      })
    );

    await expect(output).resolves.toEqual(
      InventoryActions.addItemSucceeded({
        item: {
          id: 'item-1',
          name: 'Milk',
          barcode: 'B001',
          description: null,
          uom: 'ltr',
          isActive: true,
          currentStock: 0,
          unitPrice: 0,
          stockValueAtSalesPrice: 0,
          reorderLevel: 0,
          stockStatus: 'critical',
          hsnCode: '0401',
          defaultTaxRatePercent: 5,
          defaultTaxIncluded: false,
          unitCode: null,
          quantityScale: 0,
        },
      })
    );
  });

  it('maps active-shop error on add failure', async () => {
    inventoryService.addItem.mockReturnValue(
      throwError(() => ({ error: { title: 'Shop.ActiveShopNotSelected' } }))
    );

    const output = firstValueFrom(effects.addItem$.pipe(take(1)));

    actions$.next(
      InventoryActions.addItemRequested({
        payload: {
          name: 'Milk',
          barcode: 'B001',
          description: null,
          uom: 'ltr',
          isActive: true,
          hsnCode: null,
          defaultTaxRatePercent: 0,
        },
      })
    );

    await expect(output).resolves.toEqual(
      InventoryActions.addItemFailed({
        errorMessage: 'errors.items.activeShopNotSelected',
      })
    );
  });

  it.each([
    ['Item.UnitChangeWithHistory', 'title', 'errors.items.unitChangeWithHistory'],
    ['Item.QuantityScaleInvalid', 'errors', 'errors.items.quantityScaleInvalid'],
    ['Item.QuantityScaleMismatch', 'errors', 'errors.items.quantityScaleMismatch'],
    ['Item.UomRequired', 'errors', 'errors.items.uomRequired'],
  ])('maps %s (%s) on add and update failures', async (code, where, key) => {
    const body =
      where === 'title'
        ? { title: code }
        : { title: 'Validation.Failed', errors: [{ code, description: 'English' }] };
    inventoryService.addItem.mockReturnValue(throwError(() => ({ error: body })));
    inventoryService.updateItem.mockReturnValue(throwError(() => ({ error: body })));

    const added = firstValueFrom(effects.addItem$.pipe(take(1)));
    actions$.next(
      InventoryActions.addItemRequested({
        payload: { name: 'M', barcode: 'B', description: null, uom: 'ltr', isActive: true, hsnCode: null, defaultTaxRatePercent: 0 },
      })
    );
    await expect(added).resolves.toEqual(InventoryActions.addItemFailed({ errorMessage: key }));

    const updated = firstValueFrom(effects.updateItem$.pipe(take(1)));
    actions$.next(
      InventoryActions.updateItemRequested({
        itemId: 'i',
        payload: { name: 'M', barcode: 'B', description: null, uom: 'ltr', hsnCode: null, defaultTaxRatePercent: 0 },
      })
    );
    await expect(updated).resolves.toEqual(InventoryActions.updateItemFailed({ errorMessage: key }));
  });

  it('loads items with query params and paginated response', async () => {
    inventoryService.getItems.mockReturnValue(
      of({
        items: milkInventory(),
        totalCount: 12,
        pageNumber: 2,
        pageSize: 10,
        summary: {
          totalItems: 12,
          activeItems: 11,
          inactiveItems: 1,
          runningLowStockCount: 3,
          criticalStockCount: 1,
          totalStockValueAtSalesPrice: 4500,
        },
      })
    );

    const output = firstValueFrom(effects.loadItems$.pipe(take(1)));

    actions$.next(
      InventoryActions.loadItemsRequested({
        query: {
          search: 'milk',
          status: 'active',
          pageNumber: 2,
          pageSize: 10,
        },
      })
    );

    await expect(output).resolves.toEqual(
      InventoryActions.loadItemsSucceeded({
        items: [
          {
            id: 'item-1',
            name: 'Milk',
            barcode: 'B001',
            description: null,
            uom: 'ltr',
            isActive: true,
            currentStock: 10,
            unitPrice: 45,
            stockValueAtSalesPrice: 450,
            reorderLevel: 5,
            stockStatus: 'inStock',
            hsnCode: null,
            defaultTaxRatePercent: 0,
            defaultTaxIncluded: false,
            unitCode: null,
            quantityScale: 0,
          },
        ],
        totalCount: 12,
        pageNumber: 2,
        pageSize: 10,
        summary: {
          totalItems: 12,
          activeItems: 11,
          inactiveItems: 1,
          runningLowStockCount: 3,
          criticalStockCount: 1,
          totalStockValueAtSalesPrice: 4500,
        },
      })
    );
    expect(inventoryService.getItems).toHaveBeenCalledWith({
      search: 'milk',
      status: 'active',
      pageNumber: 2,
      pageSize: 10,
    });
  });

  function milkInventory(): Item[] {
    return [
      {
        id: 'item-1',
        name: 'Milk',
        barcode: 'B001',
        description: null,
        uom: 'ltr',
        isActive: true,
        currentStock: 10,
        unitPrice: 45,
        stockValueAtSalesPrice: 450,
        reorderLevel: 5,
        stockStatus: 'inStock',
        hsnCode: null,
        defaultTaxRatePercent: 0,
        defaultTaxIncluded: false,
        unitCode: null,
        quantityScale: 0,
      },
    ];
  }

  it('reloads the latest catalog query after add success', async () => {
    latestQuery = {
      search: 'bread',
      status: 'inactive',
      pageNumber: 4,
      pageSize: 15,
    };
    inventoryService.addItem.mockReturnValue(
      of({
        id: 'item-1',
        name: 'Bread',
        barcode: 'B001',
        description: null,
        uom: 'pcs',
        isActive: false,
        currentStock: 0,
        unitPrice: 0,
        stockValueAtSalesPrice: 0,
        reorderLevel: 0,
        stockStatus: 'critical',
        hsnCode: null,
        defaultTaxRatePercent: 0,
        defaultTaxIncluded: false,
        unitCode: null,
        quantityScale: 0,
      })
    );

    const output = firstValueFrom(effects.reloadItemsAfterAdd$.pipe(take(1)));

    actions$.next(
      InventoryActions.addItemSucceeded({
        item: {
          id: 'item-1',
          name: 'Bread',
          barcode: 'B001',
          description: null,
          uom: 'pcs',
          isActive: false,
          currentStock: 0,
          unitPrice: 0,
          stockValueAtSalesPrice: 0,
          reorderLevel: 0,
          stockStatus: 'critical',
          hsnCode: null,
          defaultTaxRatePercent: 0,
          defaultTaxIncluded: false,
          unitCode: null,
          quantityScale: 0,
        },
      })
    );

    await expect(output).resolves.toEqual(
      InventoryActions.loadItemsRequested({
        query: {
          search: 'bread',
          status: 'inactive',
          pageNumber: 4,
          pageSize: 15,
        },
      })
    );
  });

  it('reloads the latest catalog query after update success', async () => {
    latestQuery = {
      search: 'milk',
      status: 'active',
      pageNumber: 2,
      pageSize: 10,
    };

    const output = firstValueFrom(effects.reloadItemsAfterUpdate$.pipe(take(1)));

    actions$.next(InventoryActions.updateItemSucceeded());

    await expect(output).resolves.toEqual(
      InventoryActions.loadItemsRequested({
        query: {
          search: 'milk',
          status: 'active',
          pageNumber: 2,
          pageSize: 10,
        },
      })
    );
  });
});
