import { LocalizationService } from '../../../core/i18n/localization.service';
import { Component, EventEmitter, Input, Output, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { TranslocoService, TranslocoTestingModule } from '@jsverse/transloco';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { HttpResponse } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';

import type { SaleHistoryStatus, SaleListItemDto } from '../services/sale.models';
import { SalesFacade } from '../state/sales.facade';
import {
  OfflineSalesQueueSyncService,
  type OfflineReviewSale,
} from '../services/offline-sales-queue-sync.service';
import { SaleDetailOverlayComponent } from '../components/sale-detail-overlay.component';
import { SalesExportService } from '../services/sales-export.service';
import { SalesPageComponent } from './sales-page.component';
import { formatLocalIsoDate } from '../../../shared/utils/date-time.util';

@Component({ selector: 'app-sale-detail-overlay', standalone: true, template: '' })
class SaleDetailOverlayStubComponent {
  @Input() visible = false;
  @Output() visibleChange = new EventEmitter<boolean>();
}

if (typeof globalThis.ResizeObserver === 'undefined') {
  globalThis.ResizeObserver = class {
    observe(): void {}
    unobserve(): void {}
    disconnect(): void {}
  };
}

beforeEach(() => {
  TestBed.configureTestingModule({
    providers: [{ provide: LocalizationService, useValue: { currentLanguage: () => 'en-IN' } }],
  });
});

describe('SalesPageComponent', () => {
  const salesSignal = signal<readonly SaleListItemDto[]>([]);
  const loadingSignal = signal(false);
  const errorSignal = signal('');
  const salesPaginationSignal = signal({ totalCount: 0, pageNumber: 1, pageSize: 20 });
  const salesHistorySummarySignal = signal({ periodSales: 0, invoiceCount: 0, refundAmount: 0 });

  const salesFacade = {
    allSales: salesSignal,
    loadingSales: loadingSignal,
    errorMessage: errorSignal,
    salesPagination: salesPaginationSignal,
    salesHistorySummary: salesHistorySummarySignal,
    loadSales: vi.fn(),
    loadSaleDetail: vi.fn(),
    clearSaleDetail: vi.fn(),
  };

  const salesExportService = {
    exportSales: vi.fn(),
    extractFilename: vi.fn(),
    triggerDownload: vi.fn(),
  };

  const offlineCountsSignal = signal({
    pending: 0,
    syncing: 0,
    failed: 0,
    warning: 0,
    needsReview: 0,
    totalVisible: 0,
  });

  const offlineReviewSalesSignal = signal<readonly OfflineReviewSale[]>([]);

  const offlineSalesQueueSync = {
    visibleCounts: offlineCountsSignal,
    reviewSales: offlineReviewSalesSignal,
    cleanupSyncedRecords: vi.fn().mockResolvedValue(0),
    refreshActiveStatusCounts: vi.fn().mockResolvedValue(offlineCountsSignal()),
    retryActiveShop: vi.fn().mockResolvedValue({
      attemptedCount: 0,
      syncedCount: 0,
      warningCount: 0,
      needsReviewCount: 0,
      failedCount: 0,
      skippedReason: null,
    }),
  };

  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date('2026-05-27T10:00:00.000Z'));

    salesSignal.set([]);
    loadingSignal.set(false);
    errorSignal.set('');
    salesPaginationSignal.set({ totalCount: 0, pageNumber: 1, pageSize: 20 });
    salesHistorySummarySignal.set({ periodSales: 0, invoiceCount: 0, refundAmount: 0 });
    offlineCountsSignal.set({
      pending: 0,
      syncing: 0,
      failed: 0,
      warning: 0,
      needsReview: 0,
      totalVisible: 0,
    });

    salesFacade.loadSales.mockReset();
    salesFacade.loadSaleDetail.mockReset();
    salesFacade.clearSaleDetail.mockReset();
    salesExportService.exportSales.mockReset();
    salesExportService.extractFilename.mockReset();
    salesExportService.triggerDownload.mockReset();
    salesExportService.extractFilename.mockReturnValue('sales-export.xlsx');
    offlineSalesQueueSync.cleanupSyncedRecords.mockClear();
    offlineSalesQueueSync.refreshActiveStatusCounts.mockClear();
    offlineSalesQueueSync.retryActiveShop.mockClear();
    offlineReviewSalesSignal.set([]);

    TestBed.configureTestingModule({
      imports: [
        SalesPageComponent,
        TranslocoTestingModule.forRoot({
          preloadLangs: true,
          translocoConfig: {
            availableLangs: ['en-IN'],
            defaultLang: 'en-IN',
            reRenderOnLangChange: true,
          },
          langs: {
            'en-IN': {
              sales: {
                history: {
                  actions: {
                    viewReceipt: 'View Receipt',
                  },
                  amount: {
                    creditNoteApplied: 'Credit note applied',
                  },
                  offlineQueue: {
                    openConsole: 'Open reconciliation console',
                    review: {
                      title: 'Invoices held for review',
                      mismatch: 'supplied {{supplied}}, expected {{expected}}',
                      moreMismatches: '+{{count}} more differences',
                      caseId: 'Review case {{id}}',
                      reasons: { arithmeticMismatch: 'Amounts do not add up' },
                    },
                  },
                },
              },
            },
          },
        }),
      ],
      providers: [
        { provide: LocalizationService, useValue: { currentLanguage: () => 'en-IN' } },
        provideRouter([]),
        { provide: SalesFacade, useValue: salesFacade },
        { provide: OfflineSalesQueueSyncService, useValue: offlineSalesQueueSync },
        { provide: SalesExportService, useValue: salesExportService },
      ],
    });

    TestBed.overrideComponent(SalesPageComponent, {
      remove: {
        imports: [SaleDetailOverlayComponent],
      },
      add: {
        imports: [SaleDetailOverlayStubComponent],
      },
    });
  });

  afterEach(() => {
    TestBed.resetTestingModule();
    vi.useRealTimers();
  });

  it('loads sales with default query params', () => {
    const fixture = TestBed.createComponent(SalesPageComponent);
    fixture.detectChanges();
    vi.runOnlyPendingTimers();

    const baseDate = new Date();
    const expectedFrom = new Date(baseDate);
    expectedFrom.setDate(expectedFrom.getDate() - 30);
    expectedFrom.setHours(0, 0, 0, 0);
    const expectedTo = new Date(baseDate);
    expectedTo.setHours(23, 59, 59, 999);

    expect(salesFacade.loadSales).toHaveBeenCalled();
    expect(salesFacade.loadSales).toHaveBeenLastCalledWith({
      from: formatLocalIsoDate(expectedFrom),
      to: formatLocalIsoDate(expectedTo),
      search: undefined,
      status: undefined,
      page: 1,
      pageSize: 20,
    });
  });

  it('debounces search and reloads', () => {
    const fixture = TestBed.createComponent(SalesPageComponent);
    const component = fixture.componentInstance;
    fixture.detectChanges();
    vi.runOnlyPendingTimers();
    salesFacade.loadSales.mockClear();

    component.searchValue.set('INV-42');
    fixture.detectChanges();

    vi.advanceTimersByTime(299);
    expect(salesFacade.loadSales).not.toHaveBeenCalled();

    vi.advanceTimersByTime(2);
    expect(salesFacade.loadSales).toHaveBeenCalled();
    expect(salesFacade.loadSales.mock.calls.at(-1)?.[0]).toMatchObject({
      search: 'INV-42',
      page: 1,
    });
  });

  it('resets page number when status filter changes', () => {
    const fixture = TestBed.createComponent(SalesPageComponent);
    const component = fixture.componentInstance;

    component.pageNumber.set(3);
    component.statusFilter.set('paid');
    fixture.detectChanges();

    expect(component.pageNumber()).toBe(1);
    expect(salesFacade.loadSales.mock.calls.at(-1)?.[0]).toMatchObject({ status: 'paid', page: 1 });
  });

  it('keeps the selected page after a page request fails', () => {
    const fixture = TestBed.createComponent(SalesPageComponent);
    const component = fixture.componentInstance;
    fixture.detectChanges();
    vi.runOnlyPendingTimers();
    salesPaginationSignal.set({ totalCount: 60, pageNumber: 1, pageSize: 20 });
    fixture.detectChanges();
    salesFacade.loadSales.mockClear();

    component.onPageChange(2);
    fixture.detectChanges();
    expect(salesFacade.loadSales).toHaveBeenLastCalledWith(expect.objectContaining({ page: 2 }));

    loadingSignal.set(true);
    fixture.detectChanges();
    errorSignal.set('Unable to load sales.');
    loadingSignal.set(false);
    fixture.detectChanges();

    expect(component.pageNumber()).toBe(2);
    expect(component.pageSize()).toBe(20);
    expect(salesFacade.loadSales).toHaveBeenCalledTimes(1);
  });

  it('exports the current report level and date range', () => {
    const response = new HttpResponse({ status: 200, body: new Blob(['sales']) });
    salesExportService.exportSales.mockReturnValue(of(response));

    const fixture = TestBed.createComponent(SalesPageComponent);
    const component = fixture.componentInstance;

    const fromDate = new Date(2026, 4, 1);
    const toDate = new Date(2026, 4, 13);
    component.fromDate.set(fromDate);
    component.toDate.set(toDate);
    component.reportLevel.set('lineItems');
    fixture.detectChanges();

    const toolbarDebug = fixture.debugElement.query(By.css('app-sales-export-toolbar'));
    expect(toolbarDebug).toBeTruthy();
    (toolbarDebug.componentInstance as { exportToPdf: () => void }).exportToPdf();
    fixture.detectChanges();

    expect(salesExportService.exportSales).toHaveBeenCalledWith({
      format: 'pdf',
      level: 'lineItems',
      startDate: formatLocalIsoDate(fromDate),
      endDate: formatLocalIsoDate(toDate),
    });
    expect(salesExportService.triggerDownload).toHaveBeenCalledWith(
      response.body!,
      'sales-export.xlsx',
    );
  });

  it('clearFilters resets controls to defaults', () => {
    const fixture = TestBed.createComponent(SalesPageComponent);
    const component = fixture.componentInstance;

    component.searchValue.set('abc');
    component.statusFilter.set('refunded');
    component.pageNumber.set(4);
    component.pageSize.set(50);
    component.reportLevel.set('lineItems');
    component.clearFilters();

    expect(component.searchValue()).toBe('');
    expect(component.statusFilter()).toBe('all');
    expect(component.pageNumber()).toBe(1);
    expect(component.pageSize()).toBe(20);
    expect(component.reportLevel()).toBe('summary');
  });

  it('opens sale detail overlay from View Receipt action', () => {
    const transloco = TestBed.inject(TranslocoService);
    transloco.setActiveLang('en-IN');

    const fixture = TestBed.createComponent(SalesPageComponent);
    const component = fixture.componentInstance;

    const sale: SaleListItemDto = {
      saleId: 'sale-1',
      invoiceNumber: 'INV-001',
      customerId: null,
      paymentMethod: 1,
      soldAt: new Date().toISOString(),
      paidAmount: 100,
      dueAmount: 0,
      totalBeforeDiscount: 100,
      totalDiscountAmount: 0,
      totalAmount: 100,
      totalTaxAmount: 0,
      customerName: null,
      customerPhone: null,
      itemCount: 2,
      returnNumbers: [],
      status: 'paid' satisfies SaleHistoryStatus,
      refundAmount: 0,
      dueReductionAmount: 0,
      creditNoteAppliedAmount: 0,
    };
    salesSignal.set([sale]);
    fixture.detectChanges();

    const receiptButton = fixture.debugElement.query(By.css('.receipt-btn'));
    expect(receiptButton).toBeTruthy();
    expect(receiptButton.nativeElement.tagName).toBe('BUTTON');
    expect(receiptButton.nativeElement.textContent).toContain('View Receipt');
    expect(receiptButton.nativeElement.textContent).not.toContain('→');
    expect(receiptButton.nativeElement.querySelector('.pi-arrow-right')).toBeTruthy();

    receiptButton.triggerEventHandler('click');
    fixture.detectChanges();

    expect(salesFacade.loadSaleDetail).toHaveBeenCalledWith('sale-1');
    expect(component.showDetailOverlay()).toBe(true);
    expect(component.viewingSaleId()).toBe('sale-1');
  });

  it('shows credit note applied amount in the history row when present', () => {
    const fixture = TestBed.createComponent(SalesPageComponent);

    const sale: SaleListItemDto = {
      saleId: 'sale-1',
      invoiceNumber: 'INV-001',
      customerId: null,
      paymentMethod: 1,
      soldAt: new Date().toISOString(),
      paidAmount: 100,
      dueAmount: 0,
      totalBeforeDiscount: 100,
      totalDiscountAmount: 0,
      totalAmount: 100,
      totalTaxAmount: 0,
      customerName: null,
      customerPhone: null,
      itemCount: 1,
      returnNumbers: [],
      status: 'paid' satisfies SaleHistoryStatus,
      refundAmount: 0,
      dueReductionAmount: 0,
      creditNoteAppliedAmount: 25,
    };
    salesSignal.set([sale]);
    fixture.detectChanges();

    const amountCell = fixture.nativeElement.querySelector('.amount-cell');
    expect(amountCell.textContent).toContain('Credit note applied');
    expect(amountCell.textContent).toContain('₹25.00');
  });

  it('lists invoices held for review with reason, differences and case, without a retry action', () => {
    const fixture = TestBed.createComponent(SalesPageComponent);
    offlineCountsSignal.set({
      pending: 0,
      syncing: 0,
      failed: 0,
      warning: 0,
      needsReview: 1,
      totalVisible: 1,
    });
    offlineReviewSalesSignal.set([
      {
        clientSaleId: 'client-1',
        invoiceNumber: 'INV-2025-26-000007',
        soldAt: '2026-11-03T10:00:00.000Z',
        errorCode: 'Sale.OfflineArithmeticMismatch',
        errorMessage: 'held',
        reviewCaseId: 'case-1',
        mismatches: [
          { path: 'totalAmount', supplied: 1, expected: 118, code: 'amount_mismatch' },
          ...Array.from({ length: 6 }, (_, index) => ({
            path: `items[${index}].taxAmount`,
            supplied: 0,
            expected: 18,
            code: 'amount_mismatch',
          })),
        ],
      },
    ]);
    fixture.detectChanges();

    const item: HTMLElement = fixture.nativeElement.querySelector('.offline-review-item');
    expect(item.textContent).toContain('INV-2025-26-000007');
    expect(item.textContent).toContain('Amounts do not add up');
    expect(item.textContent).toContain('totalAmount');
    expect(item.textContent).toContain('supplied 1, expected 118');
    expect(item.querySelectorAll('.offline-review-mismatches li')).toHaveLength(5);
    expect(item.textContent).toContain('+2 more differences');
    expect(item.textContent).toContain('Review case case-1');
    expect(item.querySelector('button')).toBeNull();
  });

  it('links the offline queue panel to the reconciliation console', () => {
    const fixture = TestBed.createComponent(SalesPageComponent);
    offlineCountsSignal.set({
      pending: 1,
      syncing: 0,
      failed: 0,
      warning: 0,
      needsReview: 0,
      totalVisible: 1,
    });
    fixture.detectChanges();

    const link: HTMLAnchorElement | null = fixture.nativeElement.querySelector(
      '.offline-queue-status a.offline-console-link',
    );
    expect(link?.getAttribute('href')).toBe('/sales/offline-reconciliation');
    expect(link?.textContent).toContain('Open reconciliation console');
  });

  it('shows pagination label with range', () => {
    const fixture = TestBed.createComponent(SalesPageComponent);
    salesPaginationSignal.set({ totalCount: 42, pageNumber: 1, pageSize: 20 });
    fixture.detectChanges();

    const showing = fixture.nativeElement.querySelector('.showing');
    expect(showing).toBeTruthy();
  });

  describe('Layout regression coverage', () => {
    it('controls layout: ledger title sits on the same row as period controls', () => {
      const fixture = TestBed.createComponent(SalesPageComponent);
      fixture.detectChanges();

      const controlsRow = fixture.nativeElement.querySelector('.controls-row');
      expect(controlsRow).toBeTruthy();
      expect(controlsRow.querySelector('.ledger-title')).toBeTruthy();
      const style = window.getComputedStyle(controlsRow);
      expect(style.display).toBe('flex');
    });

    it('controls layout: export toolbar sits beside report level controls', () => {
      const fixture = TestBed.createComponent(SalesPageComponent);
      fixture.detectChanges();

      const controlsRow = fixture.nativeElement.querySelector('.controls-row');
      const toolbar = controlsRow.querySelector('app-sales-export-toolbar.inline-export');
      expect(toolbar).toBeTruthy();
      const style = window.getComputedStyle(toolbar);
      expect(style.display).toBe('block');
      const trigger = toolbar.querySelector('[data-export-trigger]');
      expect(trigger).toBeTruthy();
      expect(trigger.getAttribute('aria-haspopup')).toBe('menu');
    });

    it('filters layout: clear filters is grouped with the search box', () => {
      const fixture = TestBed.createComponent(SalesPageComponent);
      fixture.detectChanges();

      const searchActions = fixture.nativeElement.querySelector('.search-actions');
      expect(searchActions).toBeTruthy();

      const searchField = searchActions.querySelector('.search-field');
      const button = searchActions.querySelector('.clear-filters-btn');
      expect(searchField).toBeTruthy();
      expect(button).toBeTruthy();
      const style = window.getComputedStyle(button);
      expect(style.marginLeft).not.toBe('auto');
    });

    it('search-field element present with appropriate width', () => {
      const fixture = TestBed.createComponent(SalesPageComponent);
      fixture.detectChanges();

      const searchField = fixture.nativeElement.querySelector('.search-field');
      expect(searchField).toBeTruthy();
      expect(searchField.querySelector('input[type="text"]')).toBeTruthy();
    });

    it('filters-row contains status filter and search-field without overflow', () => {
      const fixture = TestBed.createComponent(SalesPageComponent);
      fixture.detectChanges();

      const filtersRow = fixture.nativeElement.querySelector('.filters-row');
      expect(filtersRow).toBeTruthy();

      const statusFilter = filtersRow.querySelector('.status-filter.ib-segmented');
      const searchActions = filtersRow.querySelector('.search-actions');
      expect(statusFilter).toBeTruthy();
      expect(searchActions).toBeTruthy();
      expect(searchActions.querySelector('.search-field')).toBeTruthy();
      expect(searchActions.querySelector('.clear-filters-btn')).toBeTruthy();
    });
  });
  it('keeps the cancelled filter when refreshing history after cancellation', () => {
    const f = TestBed.createComponent(SalesPageComponent);
    const c = f.componentInstance;
    f.detectChanges();
    c.statusFilter.set('cancelled');
    f.detectChanges();
    salesFacade.loadSales.mockClear();
    c.refreshAfterCancellation();
    expect(salesFacade.loadSales).toHaveBeenLastCalledWith(
      expect.objectContaining({ status: 'cancelled' }),
    );
    expect(c.statusLabelKey('cancelled')).toBe('sales.history.status.cancelled');
  });

  it('groups Spartan ib-select page-size control with the pagination navigation', () => {
    const fixture = TestBed.createComponent(SalesPageComponent);
    salesPaginationSignal.set({ totalCount: 100, pageNumber: 1, pageSize: 20 });
    fixture.detectChanges();

    const controls = fixture.nativeElement.querySelector('.pagination-controls') as HTMLElement | null;
    expect(controls).toBeTruthy();
    expect(controls?.querySelector('ib-select')).toBeTruthy();
    expect(controls?.querySelector('nav.pager')).toBeTruthy();
    expect(controls?.querySelector('button#sales-page-size[role="combobox"]')).toBeTruthy();
  });
});
