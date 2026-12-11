/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import { SupplierService } from '../../suppliers/services/supplier.service';
import { knownExpiryPolicyProviders } from '../../../../tests/expiry/expiry-policy.providers';
import { signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { from, of, throwError } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { IbToastService } from '@intelibill/ui';

import { AuthService } from '../../../core/auth/auth.service';
import { AudioService } from '../../../core/services/audio.service';
import { BarcodeDetectorService } from '../../../core/services/barcode-detector.service';
import { CameraStreamService } from '../../../core/services/camera-stream.service';
import { ProductCatalogSyncService } from '../../../core/services/product-catalog-sync.service';
import {
  InventoryDraftIndexedDbService,
  type InventoryInboundDraft,
  type InventoryInboundDraftRow,
  type InventoryInboundSubmission,
} from '../../../core/storage/inventory-draft-indexeddb.service';
import { SuppliersFacade } from '../../suppliers/state/suppliers.facade';
import { BatchDraftStateService } from '../services/batch-draft-state.service';
import { BatchRowFormStateService } from '../services/batch-row-form-state.service';
import { stubMemoryStorage } from '../../billing/billing.test-utils';
import { ShopGstCatalogueContextService } from '../../../shared/gst/shop-gst-catalogue-context.service';
import { ShopService } from '../../shops/services/shop.service';
import { InventoryService } from '../services/inventory.service';
import { InventoryBatchPageComponent } from './inventory-batch-page.component';
import { ShopContextService } from '../../../core/context/shop-context.service';
import { AppReloadService } from '../../../core/services/app-reload.service';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('InventoryBatchPageComponent', () => {
  const emptyLookupResult = {
    suggestions: [] as { hsnCode: string; gstRate: number }[],
  };

  const productDetails = {
    name: 'Milk',
    description: 'Fresh milk pack',
    uom: 'ltr',
    costPrice: 42,
    mrp: 50,
    salesPrice: 48,
    supplierId: 'supplier-1',
    supplierName: 'Acme Foods',
    hsnCode: '0401',
    taxIncluded: true as boolean | null,
    taxRatePercent: 18 as number | null,
  };

  const inventoryService = {
    getProductDetailsByNameOrBarcode: vi.fn(() => of(productDetails)),
    addInventoryBatch: vi.fn(),
    lookupHsn: vi.fn(() => of(emptyLookupResult)),
    printBarcodeLabels: vi.fn(),
  };

  let storedSubmission: InventoryInboundSubmission | null = null;
  const draftStorage = {
    loadDraft: vi.fn(async () => ({ rows: [] as InventoryInboundDraftRow[], submission: storedSubmission })),
    // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Keep the mock call signature and arity.
    saveRows: vi.fn(async (..._change: unknown[]): Promise<InventoryInboundDraft | undefined> => undefined),
    // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Keep the mock call signature and arity.
    clearRows: vi.fn(async (_shop: string) => undefined),
    saveSubmission: vi.fn(async (_owner: unknown, _rows: unknown, freeze: () => InventoryInboundSubmission) => {
      storedSubmission = freeze();
      return storedSubmission;
    }),
    // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Keep the mock call signature and arity.
    settleSubmission: vi.fn(async (_submission: unknown, _savedIds: ReadonlySet<string>, _complete: boolean) =>
      [] as readonly InventoryInboundDraftRow[]),
    clearSubmission: vi.fn(async () => {
      storedSubmission = null;
    }),
  };

  const liveRole = { value: 'Owner' };
  const shopService = {
    getMyShops: vi.fn(() => of([{ shopId: 'shop-1', shopName: 'Main', role: liveRole.value, isDefault: true, lastUsedAt: null }])),
  };

  const productCatalogSync = {
    filterByName: vi.fn(() => []),
    filterByBarcode: vi.fn(() => []),
    findByName: vi.fn(() => undefined),
    findByBarcode: vi.fn((): { name: string; barcode: string } | undefined => undefined),
  };

  const suppliersFacade = {
    suppliers: signal<unknown[]>([]),
    load: vi.fn(),
  };

  const audioService = {
    prime: vi.fn(async () => undefined),
    beep: vi.fn(async () => undefined),
  };

  const barcodeDetectorService = {
    preferredEngineLabel: 'Native detector',
    start: vi.fn(async () => vi.fn()),
  };

  const cameraStreamService = {
    startPreferredCamera: vi.fn(),
    attachToVideo: vi.fn(),
    detachVideo: vi.fn(),
    stopCurrentStream: vi.fn(),
  };

  const authService = {
    session: signal({
      accessToken: 'access-token',
      refreshToken: 'refresh-token',
      accessTokenExpiresAt: new Date(Date.now() + 60_000).toISOString(),
      refreshTokenExpiresAt: new Date(Date.now() + 120_000).toISOString(),
      rememberMe: true,
      user: {
        id: 'owner-1',
        email: 'owner@test.com',
        phoneNumber: null,
        firstName: 'Owner',
        lastName: 'One',
      },
      activeShopId: 'shop-1',
      shops: [
        { shopId: 'shop-1', shopName: 'Main', role: 'Owner', isDefault: true, lastUsedAt: null },
      ],
    }),
  };

  async function setup() {
    TestBed.configureTestingModule({
      imports: [
        InventoryBatchPageComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        ...knownExpiryPolicyProviders(),
        { provide: AuthService, useValue: authService },
        { provide: InventoryService, useValue: inventoryService },
        { provide: ShopService, useValue: shopService },
        { provide: ShopGstCatalogueContextService, useValue: {
          noGst: signal(false), isRegularShop: signal(true), minHsnDigits: signal(4),
          salesHsnLookupContext: signal({ shopId: 'shop-1', salesGstMode: 'Regular' }),
        } },
        { provide: InventoryDraftIndexedDbService, useValue: draftStorage },
        { provide: ProductCatalogSyncService, useValue: productCatalogSync },
        { provide: SuppliersFacade, useValue: suppliersFacade },
        {
          provide: SupplierService,
          useValue: {
            getSupplier: vi.fn((id) => of({ supplierId: id, name: 'Acme Foods', isActive: true })),
          },
        },
        { provide: AudioService, useValue: audioService },
        { provide: BarcodeDetectorService, useValue: barcodeDetectorService },
        { provide: CameraStreamService, useValue: cameraStreamService },
        { provide: AppReloadService, useValue: { restartAtAppRoot: vi.fn() } },
      ],
    });
    TestBed.inject(ShopContextService).initialize({ userId: 'owner-1', shopId: 'shop-1' });

    const fixture = TestBed.createComponent(InventoryBatchPageComponent);
    const state = fixture.debugElement.injector.get(BatchDraftStateService);
    draftStorage.settleSubmission.mockImplementation(async (_submission, savedIds, complete) => {
      const rows = state.pendingRows().filter(row => !savedIds.has(row.clientRowId));
      if (rows.length)
        await draftStorage.saveRows('shop-1', rows);
      else await draftStorage.clearRows('shop-1');
      if (complete)
        await draftStorage.clearSubmission();
      return rows;
    });
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  beforeEach(() => {
    inventoryService.getProductDetailsByNameOrBarcode.mockReset();
    inventoryService.getProductDetailsByNameOrBarcode.mockReturnValue(of(productDetails));
    inventoryService.addInventoryBatch.mockReset();
    inventoryService.lookupHsn.mockReset();
    inventoryService.lookupHsn.mockReturnValue(of(emptyLookupResult));
    inventoryService.printBarcodeLabels.mockReset();
    liveRole.value = 'Owner';
    shopService.getMyShops.mockClear();
    draftStorage.loadDraft.mockClear();
    draftStorage.saveRows.mockClear();
    draftStorage.clearRows.mockClear();
    storedSubmission = null;
    draftStorage.saveSubmission.mockClear();
    draftStorage.saveSubmission.mockImplementation(async (_owner: unknown, _rows: unknown, freeze: () => InventoryInboundSubmission) => {
      storedSubmission = freeze();
      return storedSubmission;
    });
    draftStorage.settleSubmission.mockClear();
    draftStorage.clearSubmission.mockClear();
    suppliersFacade.load.mockClear();
    productCatalogSync.filterByName.mockClear();
    productCatalogSync.filterByBarcode.mockClear();
    productCatalogSync.findByName.mockClear();
    productCatalogSync.findByBarcode.mockClear();
    audioService.prime.mockClear();
    audioService.beep.mockClear();
    barcodeDetectorService.start.mockClear();
    cameraStreamService.startPreferredCamera.mockClear();
    cameraStreamService.attachToVideo.mockClear();
    cameraStreamService.detachVideo.mockClear();
    cameraStreamService.stopCurrentStream.mockClear();
  });

  afterEach(() => {
    TestBed.resetTestingModule();
    vi.unstubAllGlobals();
  });

  it('opens scanner from embedded barcode camera button', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;

    const button = fixture.debugElement.query(By.css('.camera-addon button'));
    button.triggerEventHandler('click');
    fixture.detectChanges();

    expect(component.isScannerOpen()).toBe(true);
    expect(audioService.prime).toHaveBeenCalledTimes(1);
  });

  it('increments quantity when scanned barcode already exists in pending rows', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const toastService = TestBed.inject(IbToastService);
    const addSpy = vi.spyOn(toastService, 'show');
    const barcode = createQrLikeBarcode();

    component.pendingRows.set([
      {
        clientRowId: 'row-1',
        itemName: 'Milk',
        barcode,
        itemDescription: null,
        uom: 'ltr',
        batchNumber: 'BN-1',
        quantity: 2,
        totalPurchaseCost: 42,
        mrp: 50,
        salesPrice: 48,
        taxRatePercent: 18,
        taxIncluded: true,
        hsnCode: null,
        expiryDate: null,
        manufacturingDate: null,
        supplierId: null,
        referenceNumber: null,
        notes: null,
        performedAt: new Date().toISOString(),
      },
    ]);

    await component.handleScannedBarcode({
      value: barcode,
      format: 'QR-CODE',
      engine: 'native',
    });

    expect(component.pendingRows()[0].quantity).toBe(3);
    expect(component.highlightedRowId()).toBe('row-1');
    expect(draftStorage.saveRows).toHaveBeenCalledTimes(1);
    expect(audioService.beep).toHaveBeenCalledTimes(1);
    expect(addSpy).toHaveBeenCalledWith(
      'success',
      expect.any(String),
      expect.stringContaining(barcode),
      expect.any(Number),
    );
  });

  it('adds a new pending row when a scanned barcode resolves to a known product', async () => {
    const barcode = createQrLikeBarcode();
    productCatalogSync.findByBarcode.mockReturnValue({
      name: 'Tea',
      barcode,
    });

    const fixture = await setup();
    const component = fixture.componentInstance;

    await component.handleScannedBarcode({
      value: barcode,
      format: 'QR-CODE',
      engine: 'zxing',
    });

    expect(component.pendingRows()).toHaveLength(1);
    expect(component.pendingRows()[0].barcode).toBe(barcode);
    expect(component.pendingRows()[0].itemName).toBe('Tea');
    expect(component.scannerSessionCount()).toBe(1);
    expect(component.scannerLastAction()).toBe('inventory.scannerActionAdded');
    expect(audioService.beep).toHaveBeenCalledTimes(1);
  });

  it('adds a new pending row on scanner cache miss when API returns product details', async () => {
    const barcode = createQrLikeBarcode();
    productCatalogSync.findByBarcode.mockReturnValue(undefined);

    const fixture = await setup();
    const component = fixture.componentInstance;
    const toastService = TestBed.inject(IbToastService);
    const addSpy = vi.spyOn(toastService, 'show');
    component.isScannerOpen.set(true);

    await component.handleScannedBarcode({
      value: barcode,
      format: 'QR-CODE',
      engine: 'zxing',
    });

    expect(inventoryService.getProductDetailsByNameOrBarcode).toHaveBeenCalledWith(
      undefined,
      barcode,
    );
    expect(component.pendingRows()).toHaveLength(1);
    expect(component.pendingRows()[0].itemName).toBe(productDetails.name);
    expect(component.pendingRows()[0].barcode).toBe(barcode);
    expect(component.scannerLastAction()).toBe('inventory.scannerActionAdded');
    expect(component.isScannerOpen()).toBe(true);
    expect(addSpy).toHaveBeenCalledTimes(1);
    expect(addSpy).toHaveBeenCalledWith(
      'success',
      expect.any(String),
      expect.stringContaining(barcode),
      expect.any(Number),
    );
  });

  it('populates form, closes scanner, and shows pricing review guard when scanned product is missing pricing', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const barcode = createQrLikeBarcode();

    productCatalogSync.findByBarcode.mockReturnValue(undefined);

    inventoryService.getProductDetailsByNameOrBarcode.mockReturnValue(
      of({ ...productDetails, uom: 'Unit', costPrice: 0, mrp: 0, salesPrice: 0 }),
    );
    component.isScannerOpen.set(true);

    await component.handleScannedBarcode({
      value: barcode,
      format: 'QR-CODE',
      engine: 'zxing',
    });

    expect(component.pendingRows()).toHaveLength(0);
    expect(component.batchRowForm.form.controls.itemName.value).toBe(productDetails.name);
    expect(component.batchRowForm.form.controls.barcode.value).toBe(barcode);
    expect(component.batchRowForm.optionalDetailsExpanded()).toBe(true);
    expect(component.batchRowForm.pricingGuardVisible()).toBe(true);
    expect(component.batchRowForm.form.controls.mrp.touched).toBe(true);
    expect(component.batchRowForm.form.controls.salesPrice.touched).toBe(true);
    expect(component.scannerLastAction()).toBe('inventory.scannerActionReview');
    expect(component.isScannerOpen()).toBe(false);
  });

  it('populates form and removes row when editing a pending row', async () => {
    suppliersFacade.suppliers.set([
      {
        supplierId: 'supplier-1',
        name: 'Acme Foods',
        email: null,
        contactPerson: null,
        mobileNumber: null,
        gstin: null,
        addressLine1: null,
        addressLine2: null,
        city: null,
        state: null,
        country: null,
        postalCode: null,
        notes: null,
        isActive: true,
      },
    ]);

    const fixture = await setup();
    const component = fixture.componentInstance;

    component.pendingRows.set([
      {
        clientRowId: 'row-edit-1',
        itemName: 'Milk',
        barcode: 'B010',
        itemDescription: 'Fresh milk pack',
        uom: 'ltr',
        batchNumber: 'BN-EDIT-1',
        quantity: 3,
        totalPurchaseCost: 42,
        mrp: 50,
        salesPrice: 48,
        taxRatePercent: 18,
        taxIncluded: true,
        hsnCode: null,
        expiryDate: '2026-12-31',
        manufacturingDate: '2026-01-01',
        supplierId: 'supplier-1',
        referenceNumber: 'REF-001',
        notes: 'Handle with care',
        performedAt: new Date().toISOString(),
      },
    ]);

    component.onEditRow('row-edit-1');

    expect(component.pendingRows()).toHaveLength(0);
    await fixture.whenStable();
    expect(component.batchRowForm.form.controls.itemName.value).toBe('Milk');
    expect(component.batchRowForm.form.controls.barcode.value).toBe('B010');
    expect(component.batchRowForm.form.controls.itemDescription.value).toBe('Fresh milk pack');
    expect(component.batchRowForm.form.controls.batchNumber.value).toBe('BN-EDIT-1');
    expect(component.batchRowForm.form.controls.quantity.value).toBe(3);
    expect(component.batchRowForm.form.controls.supplierName.value).toBe('Acme Foods');
    expect(draftStorage.saveRows).toHaveBeenCalledWith('shop-1', [], expect.anything(), expect.anything());
  });

  it('closes scanner when scanned product cannot be added as a row', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const toastService = TestBed.inject(IbToastService);
    const addSpy = vi.spyOn(toastService, 'show');
    const barcode = createQrLikeBarcode();

    productCatalogSync.findByBarcode.mockReturnValue(undefined);
    inventoryService.getProductDetailsByNameOrBarcode.mockReturnValue(
      throwError(() => new Error('lookup failed')),
    );
    component.isScannerOpen.set(true);

    await component.handleScannedBarcode({
      value: barcode,
      format: 'QR-CODE',
      engine: 'zxing',
    });

    expect(inventoryService.getProductDetailsByNameOrBarcode).toHaveBeenCalledWith(
      undefined,
      barcode,
    );
    expect(component.pendingRows()).toHaveLength(0);
    expect(component.batchRowForm.pricingGuardVisible()).toBe(false);
    expect(component.scannerLastAction()).toBe('inventory.scannerActionReview');
    expect(component.isScannerOpen()).toBe(false);
    expect(addSpy).toHaveBeenCalledTimes(1);
    expect(addSpy).toHaveBeenCalledWith('warn', expect.any(String), undefined, expect.any(Number));
  });

  it('keeps scanner in review flow when cache misses and API returns no usable product', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const toastService = TestBed.inject(IbToastService);
    const addSpy = vi.spyOn(toastService, 'show');
    const barcode = createQrLikeBarcode();

    productCatalogSync.findByBarcode.mockReturnValue(undefined);

    inventoryService.getProductDetailsByNameOrBarcode.mockReturnValue(
      of({ ...productDetails, name: '' }),
    );
    component.isScannerOpen.set(true);

    await component.handleScannedBarcode({
      value: barcode,
      format: 'QR-CODE',
      engine: 'zxing',
    });

    expect(inventoryService.getProductDetailsByNameOrBarcode).toHaveBeenCalledWith(
      undefined,
      barcode,
    );
    expect(component.pendingRows()).toHaveLength(0);
    expect(component.batchRowForm.pricingGuardVisible()).toBe(false);
    expect(component.scannerLastAction()).toBe('inventory.scannerActionReview');
    expect(component.isScannerOpen()).toBe(false);
    expect(addSpy).toHaveBeenCalledTimes(1);
    expect(addSpy).toHaveBeenCalledWith('warn', expect.any(String), undefined, expect.any(Number));
  });

  it('splits save requests into chunks of 100 when more than 100 rows exist', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;

    const rows = Array.from({ length: 205 }, (_, index) =>
      createDraftRow(`row-${index + 1}`, `Item ${index + 1}`, `BC-${index + 1}`),
    );

    inventoryService.addInventoryBatch.mockImplementation(
      (payload: { items: Array<{ clientRowId: string }> }) =>
        of({
          requestedCount: payload.items.length,
          successCount: payload.items.length,
          failedCount: 0,
          succeeded: payload.items.map((item) => ({
            clientRowId: item.clientRowId,
            result: createResult(item.clientRowId),
          })),
          failed: [],
        }),
    );

    component.pendingRows.set(rows);
    component.onSaveAll();
    await fixture.whenStable();

    expect(inventoryService.addInventoryBatch).toHaveBeenCalledTimes(3);
    expect(inventoryService.addInventoryBatch.mock.calls[0][0].items).toHaveLength(100);
    expect(inventoryService.addInventoryBatch.mock.calls[1][0].items).toHaveLength(100);
    expect(inventoryService.addInventoryBatch.mock.calls[2][0].items).toHaveLength(5);
    expect(component.pendingRows()).toHaveLength(0);
    expect(component.saveSummary()?.requestedCount).toBe(205);
    expect(component.saveSummary()?.successCount).toBe(205);
    expect(component.saveSummary()?.failedCount).toBe(0);
    expect(draftStorage.clearRows).toHaveBeenCalled();
  });

  it('retains failed rows across chunks and persists only failed rows', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;

    const rows = Array.from({ length: 205 }, (_, index) =>
      createDraftRow(`row-${index + 1}`, `Item ${index + 1}`, `BC-${index + 1}`),
    );

    inventoryService.addInventoryBatch
      .mockReturnValueOnce(
        of({
          requestedCount: 100,
          successCount: 99,
          failedCount: 1,
          succeeded: rows.slice(1, 100).map((row) => ({
            clientRowId: row.clientRowId,
            result: createResult(row.clientRowId),
          })),
          failed: [
            {
              clientRowId: rows[0].clientRowId,
              itemName: rows[0].itemName,
              barcode: rows[0].barcode,
              errors: [{ code: 'Inventory.SomeRule', description: 'Row failed in chunk 1' }],
              retryable: false,
            },
          ],
        }),
      )
      .mockReturnValueOnce(
        of({
          requestedCount: 100,
          successCount: 99,
          failedCount: 1,
          succeeded: rows.slice(101, 200).map((row) => ({
            clientRowId: row.clientRowId,
            result: createResult(row.clientRowId),
          })),
          failed: [
            {
              clientRowId: rows[100].clientRowId,
              itemName: rows[100].itemName,
              barcode: rows[100].barcode,
              errors: [{ code: 'Inventory.SomeRule', description: 'Row failed in chunk 2' }],
              retryable: false,
            },
          ],
        }),
      )
      .mockReturnValueOnce(
        of({
          requestedCount: 5,
          successCount: 5,
          failedCount: 0,
          succeeded: rows.slice(200).map((row) => ({
            clientRowId: row.clientRowId,
            result: createResult(row.clientRowId),
          })),
          failed: [],
        }),
      );

    component.pendingRows.set(rows);
    component.onSaveAll();
    await fixture.whenStable();

    expect(component.pendingRows().map((row) => row.clientRowId)).toEqual([
      rows[0].clientRowId,
      rows[100].clientRowId,
    ]);
    expect(component.saveSummary()?.requestedCount).toBe(205);
    expect(component.saveSummary()?.successCount).toBe(203);
    expect(component.saveSummary()?.failedCount).toBe(2);
    expect(draftStorage.saveRows).toHaveBeenCalled();
    expect(draftStorage.clearRows).not.toHaveBeenCalled();
  });

  it('keeps unsent rows when a later chunk request fails', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;

    const rows = Array.from({ length: 205 }, (_, index) =>
      createDraftRow(`row-${index + 1}`, `Item ${index + 1}`, `BC-${index + 1}`),
    );

    inventoryService.addInventoryBatch
      .mockReturnValueOnce(
        of({
          requestedCount: 100,
          successCount: 99,
          failedCount: 1,
          succeeded: rows.slice(1, 100).map((row) => ({
            clientRowId: row.clientRowId,
            result: createResult(row.clientRowId),
          })),
          failed: [
            {
              clientRowId: rows[0].clientRowId,
              itemName: rows[0].itemName,
              barcode: rows[0].barcode,
              errors: [{ code: 'Inventory.SomeRule', description: 'Row failed in chunk 1' }],
              retryable: false,
            },
          ],
        }),
      )
      .mockReturnValueOnce(
        throwError(() => ({
          error: {
            errors: [{ code: 'Inventory.ServerError', description: 'Chunk failed unexpectedly' }],
              retryable: false,
          },
        })),
      );

    component.pendingRows.set(rows);
    component.onSaveAll();
    await fixture.whenStable();

    expect(component.pendingRows()).toHaveLength(106);
    expect(component.pendingRows()[0].clientRowId).toBe(rows[0].clientRowId);
    expect(component.saveSummary()?.successCount).toBe(99);
    expect(component.saveSummary()?.failedCount).toBe(1);
  });

  it.each([
    { purchaseTaxIncluded: true, taxIncluded: true },
    { purchaseTaxIncluded: true, taxIncluded: false },
    { purchaseTaxIncluded: false, taxIncluded: true },
    { purchaseTaxIncluded: false, taxIncluded: false },
  ])(
    'sends purchase $purchaseTaxIncluded and sales $taxIncluded as chosen, without draft bookkeeping',
    async ({ purchaseTaxIncluded, taxIncluded }) => {
      const fixture = await setup();
      const component = fixture.componentInstance;
      inventoryService.addInventoryBatch.mockImplementation(
        (payload: { items: Array<{ clientRowId: string }> }) => of(allSucceeded(payload.items)),
      );

      component.pendingRows.set([
        createDraftRow('row-1', 'Milk', 'BC-1', { purchaseTaxIncluded, taxIncluded }),
      ]);
      component.onSaveAll();
      await fixture.whenStable();

      const [item] = inventoryService.addInventoryBatch.mock.calls[0][0].items;
      expect(item.purchaseTaxIncluded).toBe(purchaseTaxIncluded);
      expect(item.taxIncluded).toBe(taxIncluded);
      expect(item).not.toHaveProperty('purchaseTaxModeConfirmed');
    },
  );

  it('refuses to save draft rows stored without a purchase tax mode', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const {
      // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Omit these fields from the test payload.
      purchaseTaxIncluded: _omitted,
      // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Omit these fields from the test payload.
      purchaseTaxModeConfirmed: _marker,
      ...oldRow
    } = createDraftRow('row-1', 'Milk', 'BC-1');

    component.pendingRows.set([oldRow]);
    component.onSaveAll();
    await fixture.whenStable();

    expect(inventoryService.addInventoryBatch).not.toHaveBeenCalled();
    expect(draftStorage.saveSubmission).not.toHaveBeenCalled();
    expect(component.pendingRows()).toHaveLength(1);
  });

  it('refuses to save legacy draft rows whose purchase mode was copied from the sales mode', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const toastService = TestBed.inject(IbToastService);
    const addSpy = vi.spyOn(toastService, 'show');
    // Written by the release that copied the sales mode: a boolean is present, but never chosen.
    // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Omit these fields from the test payload.
    const { purchaseTaxModeConfirmed: _marker, ...legacyRow } = createDraftRow(
      'row-1',
      'Milk',
      'BC-1',
      {
        taxIncluded: false,
        purchaseTaxIncluded: false,
      },
    );
    const confirmedRow = createDraftRow('row-2', 'Bread', 'BC-2');

    component.pendingRows.set([legacyRow, confirmedRow]);
    fixture.detectChanges();
    component.onSaveAll();
    await fixture.whenStable();

    expect(inventoryService.addInventoryBatch).not.toHaveBeenCalled();
    expect(draftStorage.saveSubmission).not.toHaveBeenCalled();
    expect(component.pendingRows()).toHaveLength(2);
    expect(addSpy).toHaveBeenCalledWith(
      'warn',
      expect.stringContaining('inventory.purchaseTaxModeMissingRows'),
      undefined,
      expect.any(Number),
    );
    // Only the legacy row is marked as needing confirmation (mobile card + desktop table).
    expect(
      fixture.nativeElement.querySelectorAll('[data-testid="purchase-tax-unconfirmed"]').length,
    ).toBe(2);
  });

  it('asks again for the purchase mode when a legacy row is edited and marks it confirmed once chosen', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Omit these fields from the test payload.
    const { purchaseTaxModeConfirmed: _marker, ...legacyRow } = createDraftRow(
      'row-1',
      'Milk',
      'BC-1',
      {
        taxIncluded: true,
        purchaseTaxIncluded: true,
      },
    );
    const rowFormState = fixture.debugElement.injector.get(BatchRowFormStateService);

    component.pendingRows.set([legacyRow]);
    component.onEditRow('row-1');
    await fixture.whenStable();

    expect(rowFormState.form.controls.purchaseTaxIncluded.value).toBeNull();
    expect(rowFormState.buildDraftRow()).toBeNull();

    rowFormState.form.controls.purchaseTaxIncluded.setValue(false);
    const rebuilt = rowFormState.buildDraftRow();

    expect(rebuilt?.purchaseTaxIncluded).toBe(false);
    expect(rebuilt?.purchaseTaxModeConfirmed).toBe(true);
  });

  it('resends an interrupted submission of legacy rows unchanged, never held by the confirmation guard', async () => {
    // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Omit these fields from the test payload.
    const { purchaseTaxModeConfirmed: _a, ...copiedRow } = createDraftRow('row-1', 'Milk', 'BC-1', {
      taxIncluded: false,
      purchaseTaxIncluded: false,
    });
    const {
      // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Omit these fields from the test payload.
      purchaseTaxModeConfirmed: _b,
      // eslint-disable-next-line @typescript-eslint/no-unused-vars -- Omit these fields from the test payload.
      purchaseTaxIncluded: _c,
      ...missingRow
    } = createDraftRow('row-2', 'Bread', 'BC-2', { taxIncluded: true });
    storedSubmission = {
      shopId: 'shop-1',
      chunks: [{ operationKey: 'intake-legacy-0', rows: [copiedRow, missingRow] }],
      createdAt: '2026-11-01T00:00:00Z',
    };
    draftStorage.loadDraft.mockResolvedValueOnce({ rows: [copiedRow, missingRow], submission: storedSubmission });
    const fixture = await setup();
    const component = fixture.componentInstance;
    inventoryService.addInventoryBatch.mockImplementation(
      (payload: { items: Array<{ clientRowId: string }> }) => of(allSucceeded(payload.items)),
    );

    expect(component.hasInterruptedSubmission()).toBe(true);
    component.onSaveAll();
    await fixture.whenStable();

    expect(inventoryService.addInventoryBatch).toHaveBeenCalledTimes(1);
    const payload = inventoryService.addInventoryBatch.mock.calls[0][0];
    expect(payload.operationKey).toBe('intake-legacy-0');
    expect(
      payload.items.map((item: { taxIncluded: boolean; purchaseTaxIncluded: boolean }) => [
        item.taxIncluded,
        item.purchaseTaxIncluded,
      ]),
    ).toEqual([
      [false, false],
      [true, true],
    ]);
    expect(storedSubmission).toBeNull();
  });

  it('sends each chunk under its own operation key with a frozen performedAt', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const rows = Array.from({ length: 105 }, (_, index) => ({
      ...createDraftRow(`row-${index + 1}`, `Item ${index + 1}`, `BC-${index + 1}`),
      performedAt: null,
    }));
    inventoryService.addInventoryBatch.mockImplementation(
      (payload: { items: Array<{ clientRowId: string }> }) => of(allSucceeded(payload.items)),
    );

    component.pendingRows.set(rows);
    component.onSaveAll();
    await fixture.whenStable();

    const [first, second] = inventoryService.addInventoryBatch.mock.calls.map((call) => call[0]);
    expect(first.operationKey).toMatch(/^intake-.+-0$/);
    expect(second.operationKey).toMatch(/^intake-.+-1$/);
    expect(first.operationKey.length).toBeLessThanOrEqual(60);
    expect(first.items[0].performedAt).toBeTruthy();
    expect(second.items[0].performedAt).toBe(first.items[0].performedAt);
    expect(draftStorage.saveSubmission).toHaveBeenCalledTimes(1);
    expect(draftStorage.clearSubmission).toHaveBeenCalled();
    expect(component.hasInterruptedSubmission()).toBe(false);
  });

  it('resends the frozen submission unchanged after a lost response', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const rows = [
      createDraftRow('row-1', 'Milk', 'BC-1'),
      createDraftRow('row-2', 'Bread', 'BC-2'),
    ];
    inventoryService.addInventoryBatch
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 0 })))
      .mockImplementationOnce((payload: { items: Array<{ clientRowId: string }> }) =>
        of(allSucceeded(payload.items)),
      );

    component.pendingRows.set(rows);
    component.onSaveAll();
    await fixture.whenStable();

    expect(component.hasInterruptedSubmission()).toBe(true);
    expect(component.pendingRows()).toHaveLength(2);
    expect(draftStorage.clearSubmission).not.toHaveBeenCalled();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.inventory-interrupted-save')).not.toBeNull();

    // While interrupted the frozen rows cannot be changed, removed or added to.
    draftStorage.saveRows.mockClear();
    draftStorage.clearRows.mockClear();
    component.onRemoveRow('row-1');
    component.onClearAll();
    await fixture.whenStable();
    expect(component.pendingRows()).toHaveLength(2);
    expect(draftStorage.saveRows).not.toHaveBeenCalled();
    expect(draftStorage.clearRows).not.toHaveBeenCalled();

    component.onSaveAll();
    await fixture.whenStable();

    const [lost, resent] = inventoryService.addInventoryBatch.mock.calls.map((call) => call[0]);
    expect(resent).toEqual(lost);
    expect(draftStorage.saveSubmission).toHaveBeenCalledTimes(1);
    expect(component.hasInterruptedSubmission()).toBe(false);
    expect(component.pendingRows()).toHaveLength(0);
  });

  it('keeps the frozen submission when a row comes back retryable', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const rows = [
      createDraftRow('row-1', 'Milk', 'BC-1'),
      createDraftRow('row-2', 'Bread', 'BC-2'),
    ];
    inventoryService.addInventoryBatch
      .mockReturnValueOnce(
        of({
          requestedCount: 2,
          successCount: 1,
          failedCount: 1,
          succeeded: [{ clientRowId: 'row-2', result: createResult('row-2') }],
          failed: [
            {
              clientRowId: 'row-1',
              itemName: 'Milk',
              barcode: 'BC-1',
              errors: [{ code: 'Inventory.RowRetryable', description: 'Temporary problem' }],
              retryable: true,
            },
          ],
        }),
      )
      .mockImplementationOnce((payload: { items: Array<{ clientRowId: string }> }) =>
        of(allSucceeded(payload.items)),
      );

    component.pendingRows.set(rows);
    component.onSaveAll();
    await fixture.whenStable();

    expect(component.hasInterruptedSubmission()).toBe(true);
    expect(draftStorage.clearSubmission).not.toHaveBeenCalled();
    expect(component.pendingRows().map((row) => row.clientRowId)).toEqual(['row-1']);

    component.onSaveAll();
    await fixture.whenStable();

    const [first, retry] = inventoryService.addInventoryBatch.mock.calls.map((call) => call[0]);
    expect(retry).toEqual(first);
    expect(component.hasInterruptedSubmission()).toBe(false);
    expect(component.pendingRows()).toHaveLength(0);
  });

  it('keeps the frozen submission when a row is licence-blocked', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const rows = [
      createDraftRow('row-1', 'Milk', 'BC-1'),
      createDraftRow('row-2', 'Bread', 'BC-2'),
    ];
    inventoryService.addInventoryBatch
      .mockReturnValueOnce(
        of({
          requestedCount: 2,
          successCount: 1,
          failedCount: 1,
          succeeded: [{ clientRowId: 'row-2', result: createResult('row-2') }],
          failed: [
            {
              clientRowId: 'row-1',
              itemName: 'Milk',
              barcode: 'BC-1',
              errors: [{ code: 'Licence.Expired', description: 'Temporary problem' }],
              retryable: false,
            },
          ],
        }),
      )
      .mockImplementationOnce((payload: { items: Array<{ clientRowId: string }> }) =>
        of(allSucceeded(payload.items)),
      );

    component.pendingRows.set(rows);
    component.onSaveAll();
    await fixture.whenStable();

    expect(component.hasInterruptedSubmission()).toBe(true);
    expect(draftStorage.clearSubmission).not.toHaveBeenCalled();
    expect(component.pendingRows().map((row) => row.clientRowId)).toEqual(['row-1']);

    component.onSaveAll();
    await fixture.whenStable();

    const [first, retry] = inventoryService.addInventoryBatch.mock.calls.map((call) => call[0]);
    expect(retry).toEqual(first);
    expect(component.hasInterruptedSubmission()).toBe(false);
    expect(component.pendingRows()).toHaveLength(0);
  });

  it('keeps the original key when a multi-status response omits a requested row', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    component.pendingRows.set([createDraftRow('row-1', 'Milk', 'BC-1'), createDraftRow('row-2', 'Bread', 'BC-2')]);
    inventoryService.addInventoryBatch
      .mockReturnValueOnce(of({
        requestedCount: 2, successCount: 1, failedCount: 0,
        succeeded: [{ clientRowId: 'row-1', result: createResult('row-1') }], failed: [],
      }))
      .mockImplementationOnce((payload: { items: Array<{ clientRowId: string }> }) => of(allSucceeded(payload.items)));
    component.onSaveAll();
    await fixture.whenStable();
    expect(component.hasInterruptedSubmission()).toBe(true);
    expect(component.saveSummary()).toBeNull();
    expect(draftStorage.clearSubmission).not.toHaveBeenCalled();

    component.onSaveAll();
    await fixture.whenStable();
    const [first, retry] = inventoryService.addInventoryBatch.mock.calls.map(call => call[0]);
    expect(retry).toEqual(first);
    expect(component.hasInterruptedSubmission()).toBe(false);
  });

  it('keeps an interrupted submission when recovery is temporarily denied', async () => {
    storedSubmission = {
      shopId: 'shop-1',
      chunks: [
        { operationKey: 'intake-stored-0', rows: [createDraftRow('row-1', 'Milk', 'BC-1')] },
      ],
      createdAt: '2026-11-01T00:00:00Z',
    };
    const fixture = await setup();
    const component = fixture.componentInstance;
    inventoryService.addInventoryBatch.mockImplementation(
      () => throwError(() => new HttpErrorResponse({ status: 403, error: { code: 'Licence.SecuritySuspended' } })),
    );

    expect(component.hasInterruptedSubmission()).toBe(true);
    component.onSaveAll();
    await fixture.whenStable();

    expect(inventoryService.addInventoryBatch).toHaveBeenCalledTimes(1);
    expect(inventoryService.addInventoryBatch.mock.calls[0][0].operationKey).toBe(
      'intake-stored-0',
    );
    expect(storedSubmission?.chunks[0].operationKey).toBe('intake-stored-0');
    expect(component.hasInterruptedSubmission()).toBe(true);
  });

  it('withholds the draft after a role refusal until live membership confirms the role again', async () => {
    storedSubmission = {
      shopId: 'shop-1',
      chunks: [{ operationKey: 'intake-stored-0', rows: [createDraftRow('row-1', 'Milk', 'BC-1')] }],
      createdAt: '2026-11-01T00:00:00Z',
    };
    liveRole.value = 'Staff';
    // The refusal is kept on the device, so it is still there for the recreated page.
    stubMemoryStorage();
    let fixture = await setup();
    inventoryService.addInventoryBatch.mockImplementation(
      () => throwError(() => new HttpErrorResponse({ status: 403, error: { code: 'Inventory.UserIsNotOwnerOrManager' } })),
    );
    fixture.componentInstance.onSaveAll();
    await fixture.whenStable();
    expect(fixture.componentInstance.hideDraft()).toBe(true);

    // A recreated page has no memory of the refusal, and the cached session still lists Owner.
    TestBed.resetTestingModule();
    draftStorage.loadDraft.mockClear();
    let answer!: () => void;
    const pending = new Promise<void>(resolve => {
      answer = resolve;
    });
    shopService.getMyShops.mockImplementationOnce(() => from(pending.then(() => [])));
    fixture = await setup();
    const component = fixture.componentInstance;
    expect(component.hideDraft()).toBe(true);
    expect(component.roleRefusal.checking()).toBe(true);
    expect(draftStorage.loadDraft).not.toHaveBeenCalled();
    const answered = () => vi.waitFor(() => expect(component.roleRefusal.checking()).toBe(false));
    answer();
    await answered();
    component.onRecheckRole();
    await answered();
    expect(shopService.getMyShops).toHaveBeenCalledTimes(3);
    expect(component.hideDraft()).toBe(true);
    expect(draftStorage.loadDraft).not.toHaveBeenCalled();
    expect(fixture.nativeElement.querySelector('.inventory-interrupted-save')).toBeNull();

    liveRole.value = 'Owner';
    component.onRecheckRole();
    await answered();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(component.hideDraft()).toBe(false);
    expect(component.hasInterruptedSubmission()).toBe(true);
    expect(storedSubmission.chunks[0].operationKey).toBe('intake-stored-0');
    expect(inventoryService.addInventoryBatch).toHaveBeenCalledTimes(1);
  });

  it('returns a submitted row to the form when another tab froze the draft', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const row = createDraftRow('row-new', 'Curd', 'BC-9');
    const frozen = { shopId: 'shop-1', chunks: [{ operationKey: 'intake-other-0', rows: [] }], createdAt: '2026-11-01T00:00:00Z' };
    draftStorage.saveRows.mockResolvedValueOnce({ rows: [], submission: frozen });

    component.onRowSubmitted(row);
    await fixture.whenStable();

    expect(component.pendingRows()).toEqual([]);
    expect(component.hasInterruptedSubmission()).toBe(true);
    expect(component.batchRowForm.form.controls.itemName.value).toBe('Curd');
    expect(draftStorage.saveRows).toHaveBeenCalledTimes(1);
  });

  it('shows the stored rows when an edit lost to another tab', async () => {
    const kept = createDraftRow('row-2', 'Bread', 'BC-2');
    draftStorage.loadDraft.mockResolvedValueOnce({ rows: [createDraftRow('row-1', 'Milk', 'BC-1'), kept], submission: null });
    const fixture = await setup();
    const component = fixture.componentInstance;
    draftStorage.saveRows.mockResolvedValueOnce({ rows: [kept], submission: null });

    component.onEditRow('row-1');
    await fixture.whenStable();

    expect(component.pendingRows()).toEqual([kept]);
    expect(component.batchRowForm.form.controls.itemName.value).toBeFalsy();
  });

  it('resends an interrupted submission even when no draft rows remain', async () => {
    storedSubmission = {
      shopId: 'shop-1',
      chunks: [
        { operationKey: 'intake-stored-0', rows: [createDraftRow('row-1', 'Milk', 'BC-1')] },
      ],
      createdAt: '2026-11-01T00:00:00Z',
    };
    const fixture = await setup();
    const component = fixture.componentInstance;
    inventoryService.addInventoryBatch.mockImplementation(
      (payload: { items: Array<{ clientRowId: string }> }) => of(allSucceeded(payload.items)),
    );

    expect(component.hasInterruptedSubmission()).toBe(true);
    component.onSaveAll();
    await fixture.whenStable();

    expect(inventoryService.addInventoryBatch).toHaveBeenCalledTimes(1);
    expect(inventoryService.addInventoryBatch.mock.calls[0][0].operationKey).toBe(
      'intake-stored-0',
    );
    expect(storedSubmission).toBeNull();
  });

  /** Moves the tab to shop-2 the way the shop context does: detach first, then the new session. */
  function moveToShopTwo(originalSession: ReturnType<typeof authService.session>): void {
    TestBed.inject(ShopContextService).transition(
      { userId: 'owner-1', shopId: 'shop-2' },
      'cross-tab',
      () => authService.session.set({ ...originalSession, activeShopId: 'shop-2' }),
    );
  }

  it('stops sending chunks when the active shop changes mid-save', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const originalSession = authService.session();
    const rows = Array.from({ length: 105 }, (_, index) =>
      createDraftRow(`row-${index + 1}`, `Item ${index + 1}`, `BC-${index + 1}`),
    );
    inventoryService.addInventoryBatch.mockImplementation(
      (payload: { items: Array<{ clientRowId: string }> }) => {
        moveToShopTwo(originalSession);
        return of(allSucceeded(payload.items));
      },
    );

    try {
      component.pendingRows.set(rows);
      component.onSaveAll();
      await fixture.whenStable();

      expect(inventoryService.addInventoryBatch).toHaveBeenCalledTimes(1);
      expect(inventoryService.addInventoryBatch.mock.calls[0][1]).toEqual({
        userId: 'owner-1',
        shopId: 'shop-1',
        epoch: 0,
      });
      expect(draftStorage.clearSubmission).not.toHaveBeenCalled();
      expect(storedSubmission?.shopId).toBe('shop-1');
    } finally {
      authService.session.set(originalSession);
    }
  });

  it('keeps a valid form row when the draft is still loading', async () => {
    const fixture = await setup();
    const state = fixture.debugElement.injector.get(BatchRowFormStateService);
    state.loadDraftRow(createDraftRow('untouched', 'Unsaved goods', 'BC-3'));
    expect(state.buildDraftRow()).not.toBeNull();
    fixture.componentInstance.loadingDraft.set(true);
    fixture.detectChanges();

    const form: HTMLFormElement = fixture.nativeElement.querySelector('.row-form');
    form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    expect(state.form.controls.itemName.value).toBe('Unsaved goods');
    expect(form.querySelector<HTMLButtonElement>('[type="submit"]')?.disabled).toBe(true);
    expect(draftStorage.saveRows).not.toHaveBeenCalled();
  });

  it('keeps a row added while the save was running', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const rows = [createDraftRow('row-1', 'Milk', 'BC-1')];
    const added = createDraftRow('row-added', 'Bread', 'BC-2');
    inventoryService.addInventoryBatch.mockImplementation(
      (payload: { items: Array<{ clientRowId: string }> }) => {
        component.pendingRows.set([...component.pendingRows(), added]);
        return of(allSucceeded(payload.items));
      },
    );

    component.pendingRows.set(rows);
    component.onSaveAll();
    await fixture.whenStable();

    expect(component.pendingRows().map((row) => row.clientRowId)).toEqual(['row-added']);
  });

  it('bulk_chunk_finishes_in_original_scope: a failure after the move never rewrites either draft', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const originalSession = authService.session();
    const rows = Array.from({ length: 105 }, (_, index) =>
      createDraftRow(`row-${index + 1}`, `Item ${index + 1}`, `BC-${index + 1}`),
    );
    inventoryService.addInventoryBatch.mockImplementation(() => {
      moveToShopTwo(originalSession);
      // The next shop's draft is now in memory, as the page loads it after the move.
      component.pendingRows.set([createDraftRow('shop-2-row', 'Bread', 'BC-900')]);
      return throwError(() => new HttpErrorResponse({ status: 0 }));
    });

    try {
      component.pendingRows.set(rows);
      draftStorage.saveRows.mockClear();
      component.onSaveAll();
      await fixture.whenStable();

      expect(inventoryService.addInventoryBatch).toHaveBeenCalledTimes(1);
      expect(draftStorage.saveRows).not.toHaveBeenCalled();
      expect(draftStorage.clearSubmission).not.toHaveBeenCalled();
      expect(storedSubmission?.shopId).toBe('shop-1');
      expect(TestBed.inject(ShopContextService).hasMutationsInFlight()).toBe(false);
    } finally {
      authService.session.set(originalSession);
    }
  });

  it('retains the frozen submission after a key conflict', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const rows = [createDraftRow('row-1', 'Milk', 'BC-1')];
    inventoryService.addInventoryBatch
      .mockReturnValueOnce(
        throwError(
          () =>
            new HttpErrorResponse({ status: 409, error: { title: 'Operation.PayloadMismatch' } }),
        ),
      )
      .mockImplementationOnce((payload: { items: Array<{ clientRowId: string }> }) =>
        of(allSucceeded(payload.items)),
      );

    component.pendingRows.set(rows);
    component.onSaveAll();
    await fixture.whenStable();

    expect(draftStorage.clearSubmission).not.toHaveBeenCalled();
    expect(component.hasInterruptedSubmission()).toBe(true);
    expect(component.pendingRows()).toHaveLength(1);

    component.onSaveAll();
    await fixture.whenStable();

    const [refused, fresh] = inventoryService.addInventoryBatch.mock.calls.map((call) => call[0]);
    expect(fresh).toEqual(refused);
  });

  it('sends nothing when the submission cannot be stored first', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    draftStorage.saveSubmission.mockRejectedValueOnce(new Error('quota'));

    component.pendingRows.set([createDraftRow('row-1', 'Milk', 'BC-1')]);
    component.onSaveAll();
    await fixture.whenStable();

    expect(inventoryService.addInventoryBatch).not.toHaveBeenCalled();
    expect(component.pendingRows()).toHaveLength(1);
    expect(component.isSaving()).toBe(false);
  });

  it('prepares successful inbound rows for barcode label printing with saved batch quantities', async () => {
    const fixture = await setup();
    const component = fixture.componentInstance;
    const succeededRows = [
      {
        clientRowId: 'row-1',
        result: {
          itemId: 'item-1',
          itemName: 'Milk',
          barcode: 'B001',
          inventoryBatchId: 'batch-1',
          batchNumber: 'BN-1',
          batchQuantity: 4,
          totalQuantity: 4,
          supplierId: null,
          stockTransactionId: 'tx-1',
          performedAt: new Date().toISOString(),
        },
      },
    ];

    component.onPrintSuccessfulRows(succeededRows);

    expect(component.barcodeLabelPrintDialogVisible()).toBe(true);
    expect(component.barcodeLabelPrintCandidates()).toEqual([
      {
        itemId: 'item-1',
        itemName: 'Milk',
        barcode: 'B001',
        inventoryBatchId: 'batch-1',
        quantity: 4,
      },
    ]);
  });

  function createDraftRow(
    clientRowId: string,
    itemName: string,
    barcode: string,
    overrides: Partial<{
      hsnCode: string | null;
      supplierId: string | null;
      taxIncluded: boolean;
      purchaseTaxIncluded: boolean;
    }> = {},
  ): InventoryInboundDraftRow {
    return {
      clientRowId,
      itemName,
      barcode,
      itemDescription: null,
      uom: 'unit',
      batchNumber: 'BN-20260101-ABCDE',
      quantity: 1,
      totalPurchaseCost: 10,
      mrp: 12,
      salesPrice: 11,
      taxRatePercent: 5,
      taxIncluded: overrides.taxIncluded ?? true,
      purchaseTaxIncluded: overrides.purchaseTaxIncluded ?? overrides.taxIncluded ?? true,
      purchaseTaxModeConfirmed: true,
      hsnCode: overrides.hsnCode ?? null,
      expiryDate: null,
      manufacturingDate: null,
      supplierId: overrides.supplierId ?? null,
      referenceNumber: null,
      notes: null,
      performedAt: new Date().toISOString(),
    };
  }

  function allSucceeded(items: ReadonlyArray<{ clientRowId: string }>) {
    return {
      requestedCount: items.length,
      successCount: items.length,
      failedCount: 0,
      succeeded: items.map((item) => ({
        clientRowId: item.clientRowId,
        result: createResult(item.clientRowId),
      })),
      failed: [],
    };
  }

  function createResult(suffix: string) {
    return {
      itemId: `item-${suffix}`,
      itemName: `Item ${suffix}`,
      barcode: `BC-${suffix}`,
      inventoryBatchId: `batch-${suffix}`,
      batchNumber: 'BN-20260101-ABCDE',
      batchQuantity: 1,
      totalQuantity: 1,
      supplierId: null,
      stockTransactionId: `tx-${suffix}`,
      performedAt: new Date().toISOString(),
    };
  }

  function createQrLikeBarcode() {
    return `QR|01|${crypto.randomUUID()}|TRACE|${crypto.randomUUID()}|PAYLOAD|AAAAAAAAAAAAAAAAAAAAAAAA`;
  }
});
