/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import { ShopGstCatalogueContextService } from '../../../../shared/gst/shop-gst-catalogue-context.service';
import { knownExpiryPolicyProviders } from '../../../../../tests/expiry/expiry-policy.providers';
import { provideRouter } from '@angular/router';
import { signal } from '@angular/core';
import { IDBFactory } from 'fake-indexeddb';
import { HttpErrorResponse, type HttpRequest } from '@angular/common/http';
import { ShopContextService } from '../../../../core/context/shop-context.service';
import { OperatingAccessHintService } from '../../../billing/status/operating-access-hint.service';
import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { NoopAnimationsModule } from '@angular/platform-browser/animations';
import { TranslocoService, TranslocoTestingModule } from '@jsverse/transloco';
import { IbToastService } from '@intelibill/ui';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { InventoryBatchesListPageComponent } from './inventory-batches-list-page.component';
import type { InventoryBatchDto } from '../../services/inventory.models';
import { SuppliersFacade } from '../../../suppliers/state/suppliers.facade';
import { API_BASE_URL } from '../../../../core/auth/auth.constants';
import { ShopPermissionsService } from '../../../../core/layout/shop-permissions.service';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('InventoryBatchesListPageComponent', () => {
  const noGst = signal(false);
  const lookupProfile = signal<object | null>({});
  let component: InventoryBatchesListPageComponent;
  let fixture: ComponentFixture<InventoryBatchesListPageComponent>;
  let httpMock: HttpTestingController;
  const isBatchPage = (request: HttpRequest<unknown>) => request.url === `${API_BASE_URL}/inventory/batches/page`;

  function flushPage(items: readonly InventoryBatchDto[] = mockBatches, totalCount = items.length, pageNumber = 1): void {
    httpMock.expectOne(isBatchPage).flush({ items, totalCount, pageNumber, pageSize: 10 });
  }

  const isOwner = signal(true);
  const scope = { userId: 'u1', shopId: 's1', epoch: 1 };

  const mockBatches: InventoryBatchDto[] = [
    {
      id: 'b1',
      shopId: 's1',
      itemId: 'i1',
      itemName: 'Rice',
      barcode: '111',
      batchNumber: 'BATCH-001',
      quantity: 10,
      originalQuantity: 10,
      costPrice: 100,
      mrp: 150,
      salesPrice: 140,
      taxRatePercent: 5,
      taxIncluded: false,
      expiryDate: null,
      manufacturingDate: null,
      supplierId: null,
      supplierName: null,
      isVoided: false,
      createdAt: new Date().toISOString(),
      updatedAt: null,
      version: 1,
      receiptValueId: 'r1',
      receiptStatus: 'Resolved',
      receiptOriginalTotalCost: 1000,
      receiptTotalCost: 1000,
      receiptVersion: 7,
      uom: null,
      quantityScale: 3,
    },
  ];

  beforeEach(async () => {
    noGst.set(false);
    lookupProfile.set({});
    vi.stubGlobal('indexedDB', new IDBFactory());
    const suppliersFacadeMock = {
      suppliers: () => [],
      load: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [
        InventoryBatchesListPageComponent,
        HttpClientTestingModule,
        NoopAnimationsModule,
        TranslocoTestingModule.forRoot({
          langs: {},
          preloadLangs: true,
        }),
      ],
      providers: [
        { provide: ShopGstCatalogueContextService, useValue: {
          noGst, salesHsnLookupContext: () => noGst() ? null : lookupProfile(),
          isRegularShop: signal(false), minHsnDigits: signal(4),
        } },
        ...knownExpiryPolicyProviders(),
        provideRouter([]),
        { provide: SuppliersFacade, useValue: suppliersFacadeMock },
        { provide: ShopContextService, useValue: { scope: signal(scope) } },
        { provide: ShopPermissionsService, useValue: { isOwnerOfActiveShop: isOwner } },
      ],
    }).compileComponents();

    vi.spyOn(TestBed.inject(OperatingAccessHintService), 'refresh').mockResolvedValue(false);
    isOwner.set(true);
    fixture = TestBed.createComponent(InventoryBatchesListPageComponent);
    component = fixture.componentInstance;
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    fixture.destroy();
    vi.unstubAllGlobals();
    vi.useRealTimers();
  });

  it('rejects tax rates above one hundred when editing a batch', () => {
    component.editForm.controls.taxRatePercent.setValue(101);
    flushPage();

    expect(component.editForm.controls.taxRatePercent.hasError('max')).toBe(true);
  });

  it('rejects whitespace-only notes for other adjustment reasons', () => {
    component.adjustmentForm.controls.reason.setValue('OtherLoss');
    component.adjustmentForm.controls.notes.setValue('   ');
    flushPage();

    expect(component.adjustmentForm.controls.notes.hasError('required')).toBe(true);
  });

  it('requests a bounded first page from the server', () => {
    const request = httpMock.expectOne(isBatchPage);
    expect(request.request.params.get('pageNumber')).toBe('1');
    expect(request.request.params.get('pageSize')).toBe('10');
    request.flush({ items: mockBatches, totalCount: 41, pageNumber: 1, pageSize: 10 });

    expect(component.batches()).toEqual(mockBatches);
  });

  it('resets to page one on search and cancels an older search', () => {
    vi.useFakeTimers();
    flushPage(mockBatches, 24);
    component.directory.openPage(2);
    expect(httpMock.expectOne(isBatchPage).request.params.get('pageNumber')).toBe('2');

    const filters = { status: 'active', fromDate: '2026-07-28', toDate: '2026-07-28' } as const;
    component.onFiltersChange({ ...filters, search: 'ric' });
    const superseded = httpMock.expectOne(isBatchPage);
    expect(superseded.request.params.get('pageNumber')).toBe('1');

    component.onFiltersChange({ ...filters, search: ' rIce ' });
    expect(superseded.cancelled).toBe(true);
    httpMock.expectNone(isBatchPage);
    vi.advanceTimersByTime(250);

    const request = httpMock.expectOne(isBatchPage);
    expect(request.request.params.get('pageNumber')).toBe('1');
    expect(request.request.params.get('status')).toBe('active');
    expect(request.request.params.get('search')).toBe('rIce');
    expect(new Date(request.request.params.get('from') ?? '').getDate()).toBe(28);
    expect(new Date(request.request.params.get('to') ?? '').getDate()).toBe(29);
    const match = { ...mockBatches[0], id: 'matching-row' };
    request.flush({ items: [match], totalCount: 1, pageNumber: 1, pageSize: 10 });
    expect(component.batches()).toEqual([match]);
  });

  it('keeps selected rows when moving to another page', () => {
    flushPage(mockBatches, 24);
    component.onBatchSelectionChange(['b1']);
    component.directory.openPage(2);
    flushPage([{ ...mockBatches[0], id: 'b2' }], 24, 2);
    component.onBatchSelectionChange(['b1', 'b2']);

    expect(component.printableCandidates().map(row => row.inventoryBatchId)).toEqual(['b1', 'b2']);
  });

  it('should load batches on init', () => {
    fixture.detectChanges();

    const req = httpMock.expectOne(isBatchPage);
    expect(req.request.method).toBe('GET');
    req.flush({ items: mockBatches, totalCount: 1, pageNumber: 1, pageSize: 10 });

    expect(component.batches().length).toBe(1);
    expect(component.batches()[0].itemName).toBe('Rice');
  });

  it('exposes a list error instead of treating a failed load as empty', () => {
    fixture.detectChanges();

    httpMock
      .expectOne(isBatchPage)
      .flush({ title: 'Inventory.LoadFailed' }, { status: 503, statusText: 'Service Unavailable' });

    expect(component.loadError()).toBe(true);
    expect(component.batches()).toEqual([]);
  });

  it('should open edit dialog with populated form', () => {
    fixture.detectChanges();
    flushPage();

    component.onEditBatch(mockBatches[0]);

    expect(component.isEditDialogOpen()).toBe(true);
    expect(component.selectedBatch()?.id).toBe('b1');
    expect(component.editForm.getRawValue()).toMatchObject({
      batchNumber: 'BATCH-001',
      mrp: 150,
      salesPrice: 140,
      taxRatePercent: 5,
      taxIncluded: false,
      reason: '',
    });
    expect('quantity' in component.editForm.controls).toBe(false);
    expect('costPrice' in component.editForm.controls).toBe(false);
  });

  it('should open adjustment dialog with default decrease form values', () => {
    fixture.detectChanges();
    flushPage();

    component.onAdjustBatch(mockBatches[0]);

    expect(component.isAdjustmentDialogOpen()).toBe(true);
    expect(component.selectedBatch()?.id).toBe('b1');
    expect(component.adjustmentForm.getRawValue()).toMatchObject({
      direction: 'Decrease',
      reason: 'Damaged',
      quantity: 1,
      performedAt: null,
      notes: '',
    });
  });

  it('should ignore adjustment attempts for voided batches', () => {
    const voidedBatch: InventoryBatchDto = {
      ...mockBatches[0],
      id: 'b2',
      batchNumber: 'BATCH-VOID',
      isVoided: true,
    };

    fixture.detectChanges();
    flushPage();

    component.onAdjustBatch(voidedBatch);

    expect(component.isAdjustmentDialogOpen()).toBe(false);
    expect(component.selectedBatch()).toBeNull();
  });

  it('should filter adjustment reasons by direction', () => {
    fixture.detectChanges();
    flushPage();

    component.onAdjustBatch(mockBatches[0]);

    component.adjustmentForm.controls.direction.setValue('Decrease');
    expect(component.adjustmentReasonOptions().map((option) => option.value)).toContain('Damaged');
    expect(component.adjustmentReasonOptions().map((option) => option.value)).not.toContain(
      'FoundStock',
    );

    component.adjustmentForm.controls.direction.setValue('Increase');
    expect(component.adjustmentReasonOptions().map((option) => option.value)).toContain(
      'FoundStock',
    );
    expect(component.adjustmentReasonOptions().map((option) => option.value)).not.toContain(
      'Damaged',
    );
  });

  it('recomputes localized adjustment options after a language switch', () => {
    flushPage();
    const transloco = TestBed.inject(TranslocoService);
    vi.spyOn(transloco, 'translate').mockImplementation(
      (key) => `${transloco.getActiveLang()}:${String(key)}`,
    );

    transloco.setActiveLang('en');
    expect(component.directionOptions()[0].label).toBe('en:inventory.adjustmentDirection.decrease');

    transloco.setActiveLang('hi');
    expect(component.directionOptions()[0].label).toBe('hi:inventory.adjustmentDirection.decrease');
  });

  it('should require notes for other gain or loss adjustment reasons', () => {
    fixture.detectChanges();
    flushPage();

    component.onAdjustBatch(mockBatches[0]);
    component.adjustmentForm.patchValue({
      direction: 'Decrease',
      reason: 'OtherLoss',
      quantity: 1,
      notes: '',
    });

    expect(component.adjustmentForm.controls.notes.hasError('required')).toBe(true);
    expect(component.adjustmentForm.invalid).toBe(true);

    component.adjustmentForm.controls.notes.setValue('Lost during count');
    expect(component.adjustmentForm.controls.notes.hasError('required')).toBe(false);
  });

  it('should preview adjusted quantity and cost impact', () => {
    fixture.detectChanges();
    flushPage();

    component.onAdjustBatch(mockBatches[0]);
    component.adjustmentForm.patchValue({
      direction: 'Decrease',
      quantity: 2.5,
    });

    expect(component.adjustmentPreview()).toEqual({
      batchQuantityBefore: 10,
      batchQuantityAfter: 7.5,
      unitCost: 100,
      costImpact: -250,
    });

    component.adjustmentForm.patchValue({
      direction: 'Increase',
      quantity: 3,
    });

    expect(component.adjustmentPreview()).toEqual({
      batchQuantityBefore: 10,
      batchQuantityAfter: 13,
      unitCost: 100,
      costImpact: 300,
    });
  });

  it('edits prices in place through the prices endpoint without quantity, cost or supplier', () => {
    fixture.detectChanges();
    flushPage();

    component.onBatchTableAction({ action: 'edit', batchId: 'b1' });
    component.editForm.patchValue({ mrp: 160, salesPrice: 150, reason: '  New MRP  ' });

    component.onSaveEdit();

    const editReq = httpMock.expectOne(`${API_BASE_URL}/inventory/batches/b1/prices`);
    expect(editReq.request.method).toBe('PUT');
    expect(editReq.request.body).toEqual({
      expectedVersion: 1,
      mrp: 160,
      salesPrice: 150,
      taxRatePercent: 5,
      taxIncluded: false,
      batchNumber: 'BATCH-001',
      expiryDate: null,
      manufacturingDate: null,
      reason: 'New MRP',
    });
    editReq.flush({ batchId: 'b1', version: 2, priceRevisionId: 'rev-1' });

    const reloadReq = httpMock.expectOne(isBatchPage);
    expect(reloadReq.request.method).toBe('GET');
    expect(component.isEditDialogOpen()).toBe(false);
  });

  it('keeps sales price at or below MRP when editing prices', () => {
    flushPage();
    component.onEditBatch(mockBatches[0]);

    component.editForm.patchValue({ salesPrice: 151 });

    expect(component.editForm.hasError('salesPriceExceedsMrp')).toBe(true);
    component.onSaveEdit();
    httpMock.expectNone(`${API_BASE_URL}/inventory/batches/b1/prices`);
  });

  it('should send adjustment request and reload batches on success', () => {
    fixture.detectChanges();
    flushPage();

    component.onAdjustBatch(mockBatches[0]);
    component.adjustmentForm.patchValue({
      direction: 'Decrease',
      reason: 'Damaged',
      quantity: 2,
      performedAt: new Date('2026-05-05T08:30'),
      notes: 'Damaged while unloading',
    });

    component.onSaveAdjustment();

    const adjustReq = httpMock.expectOne(`${API_BASE_URL}/inventory/batches/b1/adjust`);
    expect(adjustReq.request.method).toBe('POST');
    expect(adjustReq.request.body).toEqual({
      direction: 'Decrease',
      reason: 'Damaged',
      quantity: 2,
      performedAt: new Date('2026-05-05T08:30').toISOString(),
      notes: 'Damaged while unloading',
    });
    adjustReq.flush({
      adjustmentId: 'adjustment-1',
      adjustmentNumber: 'ADJ-0001',
      quantity: 2,
      unitCost: 100,
      costImpact: -200,
      batchQuantityBefore: 10,
      batchQuantityAfter: 8,
      inventoryQuantityBefore: 20,
      inventoryQuantityAfter: 18,
      stockTransactionId: 'tx-1',
      performedAt: '2026-05-05T03:00:00.000Z',
    });

    const reloadReq = httpMock.expectOne(isBatchPage);
    expect(reloadReq.request.method).toBe('GET');
    expect(component.isAdjustmentDialogOpen()).toBe(false);
  });

  it('should send void request when onVoidBatch is called', () => {
    fixture.detectChanges();
    flushPage();

    component.onVoidBatch('b1');

    const voidReq = httpMock.expectOne(`${API_BASE_URL}/inventory/batches/b1/void`);
    expect(voidReq.request.method).toBe('POST');
    voidReq.flush({});

    httpMock.expectOne(isBatchPage);
  });

  it('sends the shown version with a batch edit and refreshes on a version conflict', () => {
    fixture.detectChanges();
    flushPage();
    component.onEditBatch(mockBatches[0]);

    component.onSaveEdit();
    const req = httpMock.expectOne(`${API_BASE_URL}/inventory/batches/b1/prices`);
    expect(req.request.body.expectedVersion).toBe(1);
    req.flush({ title: 'Inventory.BatchVersionConflict' }, { status: 409, statusText: 'Conflict' });

    httpMock.expectOne(isBatchPage);
    expect(component.isEditDialogOpen()).toBe(false);
  });

  it('explains why a consumed receipt cannot be voided', () => {
    fixture.detectChanges();
    flushPage();
    const show = vi.spyOn(TestBed.inject(IbToastService), 'show');

    component.onVoidBatch('b1');
    httpMock
      .expectOne(`${API_BASE_URL}/inventory/batches/b1/void`)
      .flush({ title: 'Inventory.BatchConsumed' }, { status: 409, statusText: 'Conflict' });

    expect(show).toHaveBeenCalledWith(
      'danger',
      expect.stringContaining('inventory.batchConsumed'),
      undefined,
      3500,
    );
  });

  it('explains that a billed receipt lot is voided through its bill', () => {
    fixture.detectChanges();
    flushPage();
    const show = vi.spyOn(TestBed.inject(IbToastService), 'show');

    component.onVoidBatch('b1');
    httpMock
      .expectOne(`${API_BASE_URL}/inventory/batches/b1/void`)
      .flush({ code: 'SupplierBill.LotOnBill', title: 'SupplierBill.LotOnBill' }, { status: 409, statusText: 'Conflict' });

    expect(show).toHaveBeenCalledWith(
      'danger',
      expect.stringContaining('supplierBills.errors.lotOnBill'),
      undefined,
      3500,
    );
  });

  it('counts a batch against the version it was shown and requires a reason', () => {
    fixture.detectChanges();
    flushPage();

    component.onBatchTableAction({ action: 'count', batchId: 'b1' });
    expect(component.isCountDialogOpen()).toBe(true);
    expect(component.countForm.controls.countedQuantity.value).toBe(10);
    expect(component.countForm.valid).toBe(false);

    component.countForm.setValue({ countedQuantity: 8, reason: '  Shelf count  ' });
    expect(component.countPreview()?.difference).toBe(-2);
    component.onSaveCount();

    const req = httpMock.expectOne(`${API_BASE_URL}/inventory/batches/b1/count`);
    expect(req.request.body).toEqual(
      expect.objectContaining({ expectedVersion: 1, countedQuantity: 8, reason: 'Shelf count' }),
    );
    expect(req.request.body.operationKey).toMatch(/^count-/);
    req.flush({ adjustmentNumber: 'ADJ-1', delta: -2 });

    httpMock.expectOne(isBatchPage);
    expect(component.isCountDialogOpen()).toBe(false);
  });

  it('resends an unchanged count with the same operation key, and a changed one with a new key', () => {
    fixture.detectChanges();
    flushPage();
    component.onCountBatch(mockBatches[0]);
    component.countForm.setValue({ countedQuantity: 8, reason: 'Shelf count' });

    component.onSaveCount();
    const first = httpMock.expectOne(`${API_BASE_URL}/inventory/batches/b1/count`);
    const firstKey = first.request.body.operationKey;
    first.error(new ProgressEvent('error'));

    component.onSaveCount();
    const resend = httpMock.expectOne(`${API_BASE_URL}/inventory/batches/b1/count`);
    expect(resend.request.body.operationKey).toBe(firstKey);
    resend.error(new ProgressEvent('error'));

    component.countForm.controls.countedQuantity.setValue(7);
    component.onSaveCount();
    const changed = httpMock.expectOne(`${API_BASE_URL}/inventory/batches/b1/count`);
    expect(changed.request.body.operationKey).not.toBe(firstKey);
    changed.error(new ProgressEvent('error'));
  });

  it('on a version conflict refreshes the list and never resends the stale count', () => {
    fixture.detectChanges();
    flushPage();
    const show = vi.spyOn(TestBed.inject(IbToastService), 'show');
    component.onCountBatch(mockBatches[0]);
    component.countForm.setValue({ countedQuantity: 8, reason: 'Shelf count' });

    component.onSaveCount();
    httpMock
      .expectOne(`${API_BASE_URL}/inventory/batches/b1/count`)
      .flush({ title: 'Inventory.BatchVersionConflict' }, { status: 409, statusText: 'Conflict' });

    flushPage();
    httpMock.expectNone(`${API_BASE_URL}/inventory/batches/b1/count`);
    expect(component.isCountDialogOpen()).toBe(false);
    expect(show).toHaveBeenCalledWith(
      'danger',
      expect.stringContaining('inventory.countVersionConflict'),
      undefined,
      3500,
    );
  });

  // eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
  describe('quantity precision', () => {
    const pieces: InventoryBatchDto = { ...mockBatches[0], uom: 'PCS', quantityScale: 0 };
    const weighed: InventoryBatchDto = { ...mockBatches[0], id: 'b2', uom: 'kg', quantityScale: 3, quantity: 5 };

    function load() {
      fixture.detectChanges();
      flushPage([pieces, weighed]);
    }

    it('takes a third decimal in an adjustment and previews it unrounded', () => {
      load();
      component.onAdjustBatch(weighed);
      component.adjustmentForm.patchValue({ direction: 'Decrease', quantity: 0.125 });

      expect(component.adjustmentForm.controls.quantity.valid).toBe(true);
      expect(component.adjustmentPreview()?.batchQuantityAfter).toBe(4.875);
    });

    it('refuses a fraction of a whole-unit item in an adjustment and in a count, naming the unit', () => {
      load();
      component.onAdjustBatch(pieces);
      component.adjustmentForm.patchValue({ quantity: 0.5 });

      expect(component.adjustmentForm.controls.quantity.errors).toHaveProperty('maxFractionDigits');
      expect(component.adjustmentQuantityError()).toEqual({
        key: 'common.quantity.errors.tooPreciseWhole',
        params: { unit: 'PCS', decimals: 0, step: '1' },
      });
      expect(component.adjustmentForm.controls.quantity.value).toBe(0.5);

      component.onCountBatch(pieces);
      component.countForm.patchValue({ countedQuantity: 2.5, reason: 'Shelf count' });

      expect(component.countForm.invalid).toBe(true);
      expect(component.countQuantityError()).toEqual({
        key: 'common.quantity.errors.tooPreciseWhole',
        params: { unit: 'PCS', decimals: 0, step: '1' },
      });
    });

    it('accepts a three-decimal count for a weighed item', () => {
      load();
      component.onCountBatch(weighed);
      component.countForm.patchValue({ countedQuantity: 4.875, reason: 'Shelf count' });

      expect(component.countForm.valid).toBe(true);
      expect(component.countQuantityError()).toBeNull();
    });

    it('shows the localized precision refusal when the server refuses a count', () => {
      load();
      const show = vi.spyOn(TestBed.inject(IbToastService), 'show');
      component.onCountBatch(weighed);
      component.countForm.setValue({ countedQuantity: 4, reason: 'Shelf count' });

      component.onSaveCount();
      httpMock
        .expectOne(`${API_BASE_URL}/inventory/batches/b2/count`)
        .flush({ title: 'Inventory.QuantityPrecisionExceeded' }, { status: 400, statusText: 'Bad Request' });

      expect(show).toHaveBeenCalledWith(
        'danger',
        expect.stringContaining('inventory.quantityPrecisionExceeded'),
        undefined,
        3500,
      );
    });

    it('shows the localized precision refusal, not the server detail, when an adjustment is refused', () => {
      load();
      const show = vi.spyOn(TestBed.inject(IbToastService), 'show');
      component.onAdjustBatch(weighed);
      component.adjustmentForm.patchValue({ direction: 'Decrease', quantity: 1, notes: '' });

      component.onSaveAdjustment();
      httpMock
        .expectOne(`${API_BASE_URL}/inventory/batches/b2/adjust`)
        .flush(
          { title: 'Inventory.QuantityPrecisionExceeded', detail: 'English server sentence' },
          { status: 400, statusText: 'Bad Request' },
        );

      const shown = show.mock.calls.map((args) => JSON.stringify(args)).join();
      expect(shown).toContain('inventory.quantityPrecisionExceeded');
      expect(shown).not.toContain('English server sentence');
    });
  });

  // eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
  describe('receipt cost correction', () => {
    const correctionUrl = `${API_BASE_URL}/inventory/receipts/r1/cost-corrections`;
    const waitOptions = { timeout: 5000, interval: 10 };
    const nextCorrection = () => vi.waitFor(() => httpMock.expectOne(correctionUrl), waitOptions);
    const response = {
      adjustmentId: 'a0000000-0000-4000-8000-000000000001',
      supplierLedgerEntryId: 'a0000000-0000-4000-8000-000000000002',
      receiptValueId: 'r1', batchId: 'b1', priorTotalCost: 1000, revisedTotalCost: 1100,
      delta: 100, receiptVersion: 8, performedAt: '2026-11-21T01:00:00Z',
    };

    it('posts the signed delta with a keyed operation under ordinary expiry', async () => {
      fixture.detectChanges();
      flushPage();
      const show = vi.spyOn(TestBed.inject(IbToastService), 'show');
      TestBed.inject(OperatingAccessHintService).reportRefusal(
        new HttpErrorResponse({ status: 403, error: { code: 'Licence.Expired' } }), scope,
      );

      component.onBatchTableAction({ action: 'correctCost', batchId: 'b1' });
      expect(component.isCostCorrectionDialogOpen()).toBe(true);
      expect(component.costCorrectionBlocked()).toBe(false);
      expect(component.costCorrectionForm.valid).toBe(false);

      component.costCorrectionForm.setValue({ revisedTotalCost: 1100, reason: '  Invoice revised ' });
      expect(component.costCorrectionPreview()).toMatchObject({
        originalTotal: 1000,
        currentTotal: 1000,
        delta: 100,
      });
      expect(component.costCorrectionPreview()?.deltaText).toMatch(/^\+.*100\.00$/);

      const saved = component.onSaveCostCorrection();

      const req = await nextCorrection();
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual(
        expect.objectContaining({ expectedVersion: 7, revisedTotalCost: 1100, reason: 'Invoice revised' }),
      );
      expect(Object.keys(req.request.body).sort()).toEqual(
        ['expectedVersion', 'operationKey', 'reason', 'revisedTotalCost'],
      );
      expect(req.request.body.operationKey).toMatch(/^receipt-cost-/);
      req.flush(response);
      await saved;

      flushPage();
      expect(component.isCostCorrectionDialogOpen()).toBe(false);
      expect(show).toHaveBeenCalledWith(
        'success',
        expect.stringContaining('inventory.receiptCostCorrected'),
        undefined,
        4000,
      );
    });

    it('shows a distinct source chronology refusal and keeps the entered fields', async () => {
      fixture.detectChanges();
      flushPage();
      const show = vi.spyOn(TestBed.inject(IbToastService), 'show');
      component.onCorrectReceiptCost(mockBatches[0]);
      component.costCorrectionForm.setValue({ revisedTotalCost: 1100, reason: 'Invoice revised' });
      const saved = component.onSaveCostCorrection();
      (await nextCorrection()).flush(
        { code: 'PurchaseReceipt.SourceIneligible' }, { status: 409, statusText: 'Conflict' },
      );
      await saved;
      expect(show).toHaveBeenCalledWith(
        'danger',
        expect.stringContaining('inventory.receiptCostSourceIneligible'),
        undefined,
        3500,
      );
      expect(component.costCorrectionForm.getRawValue()).toEqual({ revisedTotalCost: 1100, reason: 'Invoice revised' });
    });

    it('recovers a lost response using the frozen key and body after an explicit miss', async () => {
      fixture.detectChanges();
      flushPage();
      component.onCorrectReceiptCost(mockBatches[0]);
      component.costCorrectionForm.setValue({ revisedTotalCost: 1100, reason: 'Invoice revised' });

      const sending = component.onSaveCostCorrection();
      const first = await nextCorrection();
      const frozen = first.request.body;
      first.error(new ProgressEvent('error'));
      await sending;

      component.costCorrectionForm.controls.revisedTotalCost.setValue(1050);
      await component.onSaveCostCorrection();
      httpMock.expectNone(correctionUrl);

      const recovering = component.onRecoverCostCorrection(component.pendingCostCorrections()[0]);
      const lookup = await vi.waitFor(
        () =>
          httpMock.expectOne(
            `${API_BASE_URL}/financial-operations/receipt-cost-correction/${frozen.operationKey}`,
          ),
        waitOptions,
      );
      lookup.flush({ code: 'Operation.NotFound' }, { status: 404, statusText: 'Not Found' });
      const resend = await nextCorrection();
      expect(resend.request.body).toEqual(frozen);
      resend.flush(response);
      await recovering;
      flushPage();
      await vi.waitFor(() => expect(component.pendingCostCorrections()).toEqual([]), waitOptions);
    });

    it('on a receipt version conflict closes, refreshes and never resends', async () => {
      fixture.detectChanges();
      flushPage();
      const show = vi.spyOn(TestBed.inject(IbToastService), 'show');
      component.onCorrectReceiptCost(mockBatches[0]);
      component.costCorrectionForm.setValue({ revisedTotalCost: 900, reason: 'Credit note' });

      const saved = component.onSaveCostCorrection();
      (await nextCorrection()).flush({ title: 'PurchaseReceipt.VersionConflict' }, { status: 409, statusText: 'Conflict' });
      await saved;

      flushPage();
      httpMock.expectNone(correctionUrl);
      expect(component.isCostCorrectionDialogOpen()).toBe(false);
      expect(show).toHaveBeenCalledWith(
        'danger',
        expect.stringContaining('inventory.receiptCostVersionConflict'),
        undefined,
        3500,
      );
    });

    it('does not submit an unchanged total', () => {
      fixture.detectChanges();
      flushPage();
      component.onCorrectReceiptCost(mockBatches[0]);
      component.costCorrectionForm.setValue({ revisedTotalCost: 1000, reason: 'No change' });

      component.onSaveCostCorrection();

      httpMock.expectNone(correctionUrl);
    });

    it('shows guidance and blocks submit for a batch without a receipt value', () => {
      const unresolved: InventoryBatchDto = {
        ...mockBatches[0],
        receiptStatus: null,
        receiptValueId: null,
        receiptOriginalTotalCost: null,
        receiptTotalCost: null,
      };
      fixture.detectChanges();
      flushPage([unresolved]);

      component.onCorrectReceiptCost(unresolved);
      fixture.detectChanges();

      expect(component.isCostCorrectionDialogOpen()).toBe(true);
      expect(component.costCorrectionBlocked()).toBe(true);
      expect(component.costCorrectionPreview()).toBeNull();
      expect(document.body.querySelector('[data-testid="receipt-cost-unresolved"]')).not.toBeNull();

      component.costCorrectionForm.setValue({ revisedTotalCost: 500, reason: 'Guess' });
      component.onSaveCostCorrection();
      httpMock.expectNone(() => true);
    });

    it('refuses a revised total above the money column limit', () => {
      fixture.detectChanges();
      flushPage();
      component.onCorrectReceiptCost(mockBatches[0]);

      component.costCorrectionForm.setValue({ revisedTotalCost: 100_000_000, reason: 'Typo' });
      expect(component.costCorrectionForm.controls.revisedTotalCost.hasError('max')).toBe(true);
      component.onSaveCostCorrection();
      httpMock.expectNone(correctionUrl);

      component.costCorrectionForm.controls.revisedTotalCost.setValue(99_999_999.99);
      expect(component.costCorrectionForm.controls.revisedTotalCost.hasError('max')).toBe(false);
    });

    it('hides the delta while the revised total is empty', () => {
      fixture.detectChanges();
      flushPage();
      component.onCorrectReceiptCost(mockBatches[0]);

      component.costCorrectionForm.setValue({
        revisedTotalCost: null as unknown as number,
        reason: 'Pending',
      });
      fixture.detectChanges();

      expect(component.costCorrectionPreview()?.delta).toBeNull();
      expect(component.costCorrectionPreview()?.deltaText).toBeNull();
      expect(component.costCorrectionPreview()?.currentTotal).toBe(1000);
      expect(document.body.querySelector('[data-testid="receipt-cost-delta"]')).toBeNull();
      component.onSaveCostCorrection();
      httpMock.expectNone(correctionUrl);

      component.costCorrectionForm.controls.revisedTotalCost.setValue(900);
      fixture.detectChanges();
      expect(component.costCorrectionPreview()?.delta).toBe(-100);
      expect(document.body.querySelector('[data-testid="receipt-cost-delta"]')).not.toBeNull();
    });

    it.each([
      { title: 'PurchaseReceipt.TotalCostInvalid', status: 400 },
      { title: 'Operation.PayloadMismatch', status: 409 },
      { title: 'Auth.Forbidden', status: 403 },
    ])('shows the server detail for an unmapped refusal ($title)', async ({ title, status }) => {
      fixture.detectChanges();
      flushPage();
      const show = vi.spyOn(TestBed.inject(IbToastService), 'show');
      component.onCorrectReceiptCost(mockBatches[0]);
      component.costCorrectionForm.setValue({ revisedTotalCost: 1100, reason: 'Invoice revised' });

      const saved = component.onSaveCostCorrection();
      (await nextCorrection()).flush({ title, detail: 'Server explanation' }, { status, statusText: 'Refused' });
      await saved;

      expect(show).toHaveBeenCalledWith('danger', expect.any(String), 'Server explanation');
      expect(component.isCostCorrectionDialogOpen()).toBe(true);
      httpMock.expectNone(isBatchPage);
    });

    it('falls back to the generic message when an unmapped refusal has no detail', async () => {
      fixture.detectChanges();
      flushPage();
      const show = vi.spyOn(TestBed.inject(IbToastService), 'show');
      component.onCorrectReceiptCost(mockBatches[0]);
      component.costCorrectionForm.setValue({ revisedTotalCost: 1100, reason: 'Invoice revised' });

      const saved = component.onSaveCostCorrection();
      (await nextCorrection()).flush({ title: 'Unknown' }, { status: 400, statusText: 'Bad Request' });
      await saved;

      expect(show).toHaveBeenCalledWith(
        'danger',
        expect.any(String),
        expect.stringContaining('inventory.receiptCostError'),
      );
    });

    it('on a voided batch shows the detail, closes and reloads', async () => {
      fixture.detectChanges();
      flushPage();
      const show = vi.spyOn(TestBed.inject(IbToastService), 'show');
      component.onCorrectReceiptCost(mockBatches[0]);
      component.costCorrectionForm.setValue({ revisedTotalCost: 1100, reason: 'Invoice revised' });

      const saved = component.onSaveCostCorrection();
      (await nextCorrection()).flush(
          { title: 'PurchaseReceipt.BatchVoided', detail: 'The batch was voided.' },
          { status: 409, statusText: 'Conflict' },
        );
      await saved;

      flushPage();
      expect(component.isCostCorrectionDialogOpen()).toBe(false);
      expect(show).toHaveBeenCalledWith('danger', expect.any(String), 'The batch was voided.');
    });

    it('is not offered to a manager', () => {
      isOwner.set(false);
      fixture.detectChanges();
      flushPage();

      expect(component.canCorrectReceiptCost()).toBe(false);
      component.onBatchTableAction({ action: 'correctCost', batchId: 'b1' });

      expect(component.isCostCorrectionDialogOpen()).toBe(false);
    });

    it('is not offered on a voided batch', () => {
      fixture.detectChanges();
      flushPage();

      component.onCorrectReceiptCost({ ...mockBatches[0], isVoided: true });

      expect(component.isCostCorrectionDialogOpen()).toBe(false);
    });
  });

  it('should prepare selected batches for barcode label printing with batch quantities', () => {
    fixture.detectChanges();
    flushPage();

    component.onBatchSelectionChange(['b1']);
    component.onPrintSelectedBatches();

    expect(component.barcodeLabelPrintDialogVisible()).toBe(true);
    expect(component.barcodeLabelPrintCandidates()).toEqual([
      {
        itemId: 'i1',
        itemName: 'Rice',
        barcode: '111',
        inventoryBatchId: 'b1',
        quantity: 10,
      },
    ]);
  });

  it('should prepare a single batch row for label printing from the table action', () => {
    fixture.detectChanges();
    flushPage();

    component.onBatchTableAction({ action: 'printLabels', batchId: 'b1' });

    expect(component.barcodeLabelPrintDialogVisible()).toBe(true);
    expect(component.barcodeLabelPrintCandidates()).toEqual([
      {
        itemId: 'i1',
        itemName: 'Rice',
        barcode: '111',
        inventoryBatchId: 'b1',
        quantity: 10,
      },
    ]);
  });

  it('should open and download the PDF returned by the print API', async () => {
    const openSpy = vi.spyOn(window, 'open').mockReturnValue({} as Window);
    const createSpy = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:mock-url');

    fixture.detectChanges();
    flushPage();

    component.onBarcodeLabelPrintRequested({
      items: [{ itemId: 'i1', quantity: 10, inventoryBatchId: 'b1' }],
    });

    const printReq = httpMock.expectOne(`${API_BASE_URL}/items/barcodes/labels`);
    expect(printReq.request.method).toBe('POST');
    expect(printReq.request.body).toEqual({
      items: [{ itemId: 'i1', quantity: 10, inventoryBatchId: 'b1' }],
    });
    expect(printReq.request.responseType).toBe('blob');

    printReq.flush(new Blob(['pdf-data'], { type: 'application/pdf' }), {
      status: 200,
      statusText: 'OK',
    });

    expect(createSpy).toHaveBeenCalledTimes(1);
    expect(openSpy).toHaveBeenCalledWith('blob:mock-url', '_blank');
  });
});
