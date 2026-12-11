/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import { signal } from '@angular/core';
import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { NoopAnimationsModule } from '@angular/platform-browser/animations';
import { TranslocoService, TranslocoTestingModule } from '@jsverse/transloco';
import { IbToastService } from '@intelibill/ui';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { AuthService } from '../../../../core/auth/auth.service';
import { API_BASE_URL } from '../../../../core/auth/auth.constants';
import type {
  AdjustmentRowDto,
  InventoryAdjustmentHistoryItem,
  InventoryBatchDto,
} from '../../services/inventory.models';
import { InventoryAdjustmentsPageComponent } from './inventory-adjustments-page.component';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('InventoryAdjustmentsPageComponent', () => {
  let component: InventoryAdjustmentsPageComponent;
  let fixture: ComponentFixture<InventoryAdjustmentsPageComponent>;
  let httpMock: HttpTestingController;
  const sessionSignal = signal({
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
      lastName: 'User',
    },
    activeShopId: 'shop-1',
    shops: [{ shopId: 'shop-1', shopName: 'Main', role: 'Owner', isDefault: true, lastUsedAt: null }],
  });

  const adjustment: InventoryAdjustmentHistoryItem = {
    adjustmentId: 'adjustment-1',
    adjustmentNumber: 'ADJ-0001',
    itemId: 'item-1',
    itemName: 'Rice',
    barcode: '111',
    batchId: 'batch-1',
    batchNumber: 'BATCH-001',
    direction: 'Decrease',
    reason: 'Damaged',
    quantity: 2,
    unitCost: 100,
    costImpact: -200,
    batchQuantityBefore: 10,
    batchQuantityAfter: 8,
    inventoryQuantityBefore: 20,
    inventoryQuantityAfter: 18,
    performedAt: '2026-05-05T08:30:00.000Z',
    performedByUserId: 'user-1',
    performedByDisplayName: 'Test User',
    notes: 'Damaged',
    isVoided: false,
    voidedAt: null,
    voidedByUserId: null,
    voidedByDisplayName: null,
    voidReason: null,
    reversalStockTransactionId: null,
  };

  const batches: InventoryBatchDto[] = [
    {
      id: 'batch-1',
      shopId: 'shop-1',
      itemId: 'item-1',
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
      createdAt: '2026-05-01T00:00:00.000Z',
      updatedAt: null,
      version: 1,
      receiptValueId: null,
      receiptStatus: null,
      receiptOriginalTotalCost: null,
      receiptTotalCost: null,
      receiptVersion: null,
      uom: null,
      quantityScale: 3,
    },
    {
      id: 'batch-empty',
      shopId: 'shop-1',
      itemId: 'item-2',
      itemName: 'Sugar',
      barcode: '222',
      batchNumber: 'BATCH-EMPTY',
      quantity: 0,
      originalQuantity: 5,
      costPrice: 50,
      mrp: 70,
      salesPrice: 65,
      taxRatePercent: 5,
      taxIncluded: false,
      expiryDate: null,
      manufacturingDate: null,
      supplierId: null,
      supplierName: null,
      isVoided: false,
      createdAt: '2026-05-01T00:00:00.000Z',
      updatedAt: null,
      version: 1,
      receiptValueId: null,
      receiptStatus: null,
      receiptOriginalTotalCost: null,
      receiptTotalCost: null,
      receiptVersion: null,
      uom: null,
      quantityScale: 3,
    },
    {
      id: 'batch-voided',
      shopId: 'shop-1',
      itemId: 'item-3',
      itemName: 'Voided Oil',
      barcode: '333',
      batchNumber: 'BATCH-VOID',
      quantity: 3,
      originalQuantity: 3,
      costPrice: 200,
      mrp: 250,
      salesPrice: 240,
      taxRatePercent: 5,
      taxIncluded: false,
      expiryDate: null,
      manufacturingDate: null,
      supplierId: null,
      supplierName: null,
      isVoided: true,
      createdAt: '2026-05-01T00:00:00.000Z',
      updatedAt: null,
      version: 1,
      receiptValueId: null,
      receiptStatus: null,
      receiptOriginalTotalCost: null,
      receiptTotalCost: null,
      receiptVersion: null,
      uom: null,
      quantityScale: 3,
    },
  ];

  beforeEach(async () => {
    sessionSignal.set({
      ...sessionSignal(),
      activeShopId: 'shop-1',
      shops: [{ shopId: 'shop-1', shopName: 'Main', role: 'Owner', isDefault: true, lastUsedAt: null }],
    });

    await TestBed.configureTestingModule({
      imports: [
        InventoryAdjustmentsPageComponent,
        HttpClientTestingModule,
        NoopAnimationsModule,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [{ provide: AuthService, useValue: { session: sessionSignal } }],
    }).compileComponents();

    fixture = TestBed.createComponent(InventoryAdjustmentsPageComponent);
    component = fixture.componentInstance;
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    TestBed.resetTestingModule();
  });

  function flushInitialLoad(totalCount = 1): void {
    const historyReq = httpMock.expectOne(
      (req) => req.url === `${API_BASE_URL}/inventory/adjustments`,
    );
    expect(historyReq.request.params.get('pageNumber')).toBe('1');
    expect(historyReq.request.params.get('pageSize')).toBe('20');
    historyReq.flush({ items: [adjustment], totalCount, pageNumber: 1, pageSize: 20 });

    const batchesReq = httpMock.expectOne(`${API_BASE_URL}/inventory/batches`);
    batchesReq.flush(batches);
  }

  it('loads adjustment history and non-voided batches on init', () => {
    fixture.detectChanges();
    flushInitialLoad();

    expect(component.adjustments()).toHaveLength(1);
    expect(component.adjustments()[0].adjustmentNumber).toBe('ADJ-0001');
    expect(component.availableBatches().map((batch) => batch.id)).toEqual([
      'batch-1',
      'batch-empty',
    ]);
  });

  it('recomputes localized adjustment options after a language switch', () => {
    flushInitialLoad();
    const transloco = TestBed.inject(TranslocoService);
    vi.spyOn(transloco, 'translate').mockImplementation(
      (key) => `${transloco.getActiveLang()}:${String(key)}`,
    );

    transloco.setActiveLang('en');
    expect(component.directionOptions()[0].label).toBe(
      'en:inventory.adjustmentDirection.decrease',
    );

    transloco.setActiveLang('hi');
    expect(component.directionOptions()[0].label).toBe(
      'hi:inventory.adjustmentDirection.decrease',
    );
  });

  it('renders summary component with loaded history', () => {
    fixture.detectChanges();
    flushInitialLoad();
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelector('.desktop-table')?.textContent).toContain('ADJ-0001');
    expect(host.querySelector('.mobile-grid-container')?.textContent).toContain('Rice');
  });

  it('shows the matching adjustment count independently of the current page', () => {
    fixture.detectChanges();
    flushInitialLoad(70);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    const summaryTotal = () => host.querySelector('[data-testid="summary-total"]')?.textContent?.trim();
    expect(summaryTotal()).toBe('70');

    component.onPageChange(2);
    const page = httpMock.expectOne(request => request.url === `${API_BASE_URL}/inventory/adjustments`);
    page.flush({ items: [adjustment], totalCount: 70, pageNumber: 2, pageSize: 20 });
    fixture.detectChanges();
    expect(summaryTotal()).toBe('70');
  });

  it('allows void action only for owners on active adjustments', () => {
    fixture.detectChanges();
    flushInitialLoad();

    expect(component.canVoidAdjustment(adjustment)).toBe(true);
    expect(component.canVoidAdjustment({ ...adjustment, isVoided: true })).toBe(false);

    sessionSignal.set({
      ...sessionSignal(),
      shops: [{ shopId: 'shop-1', shopName: 'Main', role: 'Manager', isDefault: true, lastUsedAt: null }],
    });
    expect(component.canVoidAdjustment(adjustment)).toBe(false);

    sessionSignal.set({
      ...sessionSignal(),
      shops: [{ shopId: 'shop-1', shopName: 'Main', role: 'Staff', isDefault: true, lastUsedAt: null }],
    });
    expect(component.canVoidAdjustment(adjustment)).toBe(false);
  });

  it('allows staff to view adjustment history without create or void actions', () => {
    sessionSignal.set({
      ...sessionSignal(),
      shops: [{ shopId: 'shop-1', shopName: 'Main', role: 'Staff', isDefault: true, lastUsedAt: null }],
    });

    fixture.detectChanges();
    flushInitialLoad();
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(component.adjustments()).toHaveLength(1);
    expect(component.canCreateAdjustments()).toBe(false);
    expect(component.canVoidAdjustment(adjustment)).toBe(false);
    expect(host.querySelector('[data-testid="new-adjustment-action"]')).toBeNull();
    expect(host.querySelector('[data-testid="void-adjustment-action"]')).toBeNull();

    component.openNewAdjustment();
    expect(component.isAdjustmentDialogOpen()).toBe(false);
  });

  it('requires a reason before voiding an adjustment', () => {
    fixture.detectChanges();
    flushInitialLoad();

    component.onOpenVoidAdjustment(adjustment);
    expect(component.isVoidDialogOpen()).toBe(true);
    expect(component.selectedAdjustment()).toEqual(adjustment);

    component.voidForm.controls.reason.setValue('   ');
    component.onSaveVoidAdjustment();

    expect(component.voidForm.invalid).toBe(true);
    httpMock.expectNone(`${API_BASE_URL}/inventory/adjustments/adjustment-1/void`);
  });

  it('voids an adjustment and refreshes history with void metadata', () => {
    fixture.detectChanges();
    flushInitialLoad();

    component.onOpenVoidAdjustment(adjustment);
    component.voidForm.controls.reason.setValue('Duplicate stock count');
    component.onSaveVoidAdjustment();

    const voidReq = httpMock.expectOne(`${API_BASE_URL}/inventory/adjustments/adjustment-1/void`);
    expect(voidReq.request.method).toBe('POST');
    expect(voidReq.request.body).toEqual({ reason: 'Duplicate stock count' });
    voidReq.flush({
      adjustmentId: 'adjustment-1',
      reversalStockTransactionId: 'tx-reversal-1',
      batchQuantityBefore: 8,
      batchQuantityAfter: 10,
      inventoryQuantityBefore: 18,
      inventoryQuantityAfter: 20,
      voidedAt: '2026-05-05T09:00:00.000Z',
    });

    const voidedAdjustment: InventoryAdjustmentHistoryItem = {
      ...adjustment,
      isVoided: true,
      voidedAt: '2026-05-05T09:00:00.000Z',
      voidedByUserId: 'owner-1',
      voidedByDisplayName: 'Owner User',
      voidReason: 'Duplicate stock count',
      reversalStockTransactionId: 'tx-reversal-1',
    };
    const refreshHistoryReq = httpMock.expectOne(
      (req) => req.url === `${API_BASE_URL}/inventory/adjustments`,
    );
    expect(refreshHistoryReq.request.params.get('pageNumber')).toBe('1');
    refreshHistoryReq.flush({
      items: [voidedAdjustment],
      totalCount: 1,
      pageNumber: 1,
      pageSize: 20,
    });

    expect(component.isVoidDialogOpen()).toBe(false);
    expect(component.adjustments()[0].isVoided).toBe(true);
    expect(component.adjustments()[0].voidReason).toBe('Duplicate stock count');
    expect(component.adjustments()[0].reversalStockTransactionId).toBe('tx-reversal-1');
  });

  it('shows backend detail when voiding an adjustment fails', () => {
    fixture.detectChanges();
    flushInitialLoad();
    const toastService = TestBed.inject(IbToastService);
    const showSpy = vi.spyOn(toastService, 'show');

    component.onOpenVoidAdjustment(adjustment);
    component.voidForm.controls.reason.setValue('Duplicate stock count');
    component.onSaveVoidAdjustment();

    const voidReq = httpMock.expectOne(`${API_BASE_URL}/inventory/adjustments/adjustment-1/void`);
    voidReq.flush(
      { detail: 'Adjustment has already been voided.' },
      { status: 409, statusText: 'Conflict' },
    );

    expect(component.isVoidDialogOpen()).toBe(true);
    expect(component.voidSaving()).toBe(false);
    expect(showSpy).toHaveBeenCalledWith(
      'danger',
      expect.any(String),
      'Adjustment has already been voided.',
    );
  });

  it('renders owner void action and void metadata via summary component', () => {
    fixture.detectChanges();
    flushInitialLoad();
    component.adjustments.set([
      adjustment,
      {
        ...adjustment,
        adjustmentId: 'adjustment-voided',
        adjustmentNumber: 'ADJ-0002',
        isVoided: true,
        voidedAt: '2026-05-05T09:00:00.000Z',
        voidedByUserId: 'owner-1',
        voidedByDisplayName: 'Owner User',
        voidReason: 'Duplicate stock count',
        reversalStockTransactionId: 'tx-reversal-1',
      },
    ]);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelectorAll('[data-testid="void-adjustment-action"]')).toHaveLength(2);
    expect(host.textContent).toContain('Owner User');
    expect(host.textContent).toContain('Duplicate stock count');
    expect(host.textContent).toContain('tx-reversal-1');

    sessionSignal.set({
      ...sessionSignal(),
      shops: [{ shopId: 'shop-1', shopName: 'Main', role: 'Manager', isDefault: true, lastUsedAt: null }],
    });
    fixture.detectChanges();

    expect(host.querySelectorAll('[data-testid="void-adjustment-action"]')).toHaveLength(0);
  });

  it('applies filters with server-side paging', () => {
    fixture.detectChanges();
    flushInitialLoad();

    component.filterForm.patchValue({
      itemId: 'item-1',
      batchId: 'batch-1',
      direction: 'Decrease',
      reason: 'Damaged',
      from: '2026-05-01',
      to: '2026-05-05',
      includeVoided: true,
    });
    component.onApplyFilters();

    const req = httpMock.expectOne((request) => request.url === `${API_BASE_URL}/inventory/adjustments`);
    expect(req.request.params.get('pageNumber')).toBe('1');
    expect(req.request.params.get('itemId')).toBe('item-1');
    expect(req.request.params.get('batchId')).toBe('batch-1');
    expect(req.request.params.get('direction')).toBe('Decrease');
    expect(req.request.params.get('reason')).toBe('Damaged');
    expect(req.request.params.get('from')).toBe('2026-05-01');
    expect(req.request.params.get('to')).toBe('2026-05-05');
    expect(req.request.params.get('includeVoided')).toBe('true');
    req.flush({ items: [], totalCount: 0, pageNumber: 1, pageSize: 20 });
  });

  it('loads the requested page from the server', () => {
    fixture.detectChanges();
    flushInitialLoad();

    component.onPageChange(3);

    const req = httpMock.expectOne((request) => request.url === `${API_BASE_URL}/inventory/adjustments`);
    expect(req.request.params.get('pageNumber')).toBe('3');
    expect(req.request.params.get('pageSize')).toBe('20');
    req.flush({ items: [], totalCount: 41, pageNumber: 3, pageSize: 20 });
  });

  it('refreshes the selected page size and cancels a pending history request', () => {
    fixture.detectChanges();
    flushInitialLoad();
    component.filterForm.patchValue({ direction: 'Decrease' });
    const historyUrl = `${API_BASE_URL}/inventory/adjustments`;

    component.loadHistory(1, 50);
    const previous = httpMock.expectOne(request => request.url === historyUrl);

    component.loadHistory();
    const latest = httpMock.expectOne(request => request.url === historyUrl);
    expect(previous.cancelled).toBe(true);
    expect(component.loading()).toBe(true);
    expect(latest.request.params.get('pageNumber')).toBe('1');
    expect(latest.request.params.get('pageSize')).toBe('50');
    expect(latest.request.params.get('direction')).toBe('Decrease');
    latest.flush({ items: [adjustment], totalCount: 1, pageNumber: 1, pageSize: 50 });

    expect(component.pageSize()).toBe(50);
    expect(component.loading()).toBe(false);
  });

  it('creates an adjustment and refreshes history when form emits rowChange', () => {
    fixture.detectChanges();
    flushInitialLoad();

    component.openNewAdjustment();
    expect(component.isAdjustmentDialogOpen()).toBe(true);

    const dto: AdjustmentRowDto = {
      batchId: 'batch-1',
      direction: 'Decrease',
      reason: 'Damaged',
      quantity: 2,
      performedAt: new Date('2026-05-05T08:30').toISOString(),
      notes: 'Damaged while unloading',
    };
    component.onSaveAdjustment(dto);

    const adjustReq = httpMock.expectOne(`${API_BASE_URL}/inventory/batches/batch-1/adjust`);
    expect(adjustReq.request.method).toBe('POST');
    expect(adjustReq.request.body).toEqual({
      direction: 'Decrease',
      reason: 'Damaged',
      quantity: 2,
      performedAt: new Date('2026-05-05T08:30').toISOString(),
      notes: 'Damaged while unloading',
    });
    adjustReq.flush({
      adjustmentId: 'adjustment-2',
      adjustmentNumber: 'ADJ-0002',
      quantity: 2,
      unitCost: 100,
      costImpact: -200,
      batchQuantityBefore: 10,
      batchQuantityAfter: 8,
      inventoryQuantityBefore: 20,
      inventoryQuantityAfter: 18,
      stockTransactionId: 'tx-1',
      performedAt: '2026-05-05T08:30:00.000Z',
    });

    const refreshHistoryReq = httpMock.expectOne(
      (req) => req.url === `${API_BASE_URL}/inventory/adjustments`,
    );
    expect(refreshHistoryReq.request.params.get('pageNumber')).toBe('1');
    refreshHistoryReq.flush({ items: [adjustment], totalCount: 1, pageNumber: 1, pageSize: 20 });

    const refreshBatchesReq = httpMock.expectOne(`${API_BASE_URL}/inventory/batches`);
    refreshBatchesReq.flush(batches);
    expect(component.isAdjustmentDialogOpen()).toBe(false);
  });

  it('computes adjustmentBatchOptions from available batches', () => {
    fixture.detectChanges();
    flushInitialLoad();

    const opts = component.adjustmentBatchOptions();
    expect(opts.map((o) => o.id)).toEqual(['batch-1', 'batch-empty']);
    expect(opts[0].itemName).toBe('Rice');
    expect(opts[0].barcode).toBe('111');
  });

  it('carries each batch item unit and precision into the adjustment options', () => {
    fixture.detectChanges();
    httpMock.expectOne(`${API_BASE_URL}/inventory/batches`).flush(
      batches.map((batch) => ({ ...batch, uom: 'kg', quantityScale: 3 })),
    );
    httpMock
      .expectOne((request) => request.url === `${API_BASE_URL}/inventory/adjustments`)
      .flush({ items: [], totalCount: 0, pageNumber: 1, pageSize: 20 });

    expect(component.adjustmentBatchOptions()[0]).toMatchObject({ uom: 'kg', quantityScale: 3 });
  });

  it('shows the localized precision refusal instead of the English server detail', () => {
    fixture.detectChanges();
    flushInitialLoad();
    const showSpy = vi.spyOn(TestBed.inject(IbToastService), 'show');

    component.onSaveAdjustment({
      batchId: 'batch-1',
      direction: 'Decrease',
      reason: 'Damaged',
      quantity: 0.5,
      performedAt: null,
      notes: null,
    });
    httpMock
      .expectOne(`${API_BASE_URL}/inventory/batches/batch-1/adjust`)
      .flush(
        { title: 'Inventory.QuantityPrecisionExceeded', detail: 'English server sentence' },
        { status: 400, statusText: 'Bad Request' },
      );

    const shown = showSpy.mock.calls.map((args) => JSON.stringify(args)).join();
    expect(shown).toContain('inventory.quantityPrecisionExceeded');
    expect(shown).not.toContain('English server sentence');
  });
});
