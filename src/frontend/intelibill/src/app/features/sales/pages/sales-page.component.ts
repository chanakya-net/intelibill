import { CommonModule } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbKbdComponent,
  IbPageHeaderComponent,
  IbSelectComponent,
  IbShortcutRegistryService,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideArrowRight,
  LucideChevronLeft,
  LucideChevronRight,
  LucidePlus,
  LucideReceipt,
  LucideRefreshCw,
  LucideSearch,
} from '@lucide/angular';

import type { LocalizedError } from '../../../core/i18n/api-error-message.service';
import { LocaleInstantPipe } from '../../../shared/pipes/locale-instant.pipe';
import { LocaleMoneyPipe } from '../../../shared/pipes/locale-money.pipe';
import { formatLocalIsoDate } from '../../../shared/utils/date-time.util';
import { SaleDetailOverlayComponent } from '../components/sale-detail-overlay.component';
import { SalesExportToolbarComponent } from '../components/sales-export-toolbar.component';
import { OfflineSalesQueueSyncService } from '../services/offline-sales-queue-sync.service';
import type {
  SaleHistoryStatus,
  SaleListItemDto,
  SalesHistoryQueryParams,
} from '../services/sale.models';
import { getPaymentMethodLabel, getPaymentMethodSeverity } from '../services/sale.models';
import { SalesFacade } from '../state/sales.facade';
import { offlineReviewReasonKey } from '../utils/offline-sale-sync.mapper';

@Component({
  selector: 'app-sales-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    FormsModule,
    IbButtonDirective,
    IbKbdComponent,
    IbPageHeaderComponent,
    IbSelectComponent,
    IbTagComponent,
    LocaleInstantPipe,
    LocaleMoneyPipe,
    LucideArrowRight,
    LucideChevronLeft,
    LucideChevronRight,
    LucidePlus,
    LucideReceipt,
    LucideRefreshCw,
    LucideSearch,
    RouterLink,
    SaleDetailOverlayComponent,
    SalesExportToolbarComponent,
    TranslocoPipe,
  ],
  templateUrl: './sales-page.component.html',
  styleUrl: './sales-page.component.scss',
})
export class SalesPageComponent {
  private readonly salesFacade = inject(SalesFacade);
  private readonly offlineSalesQueueSync = inject(OfflineSalesQueueSyncService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly shortcuts = inject(IbShortcutRegistryService, { optional: true });
  private readonly transloco = inject(TranslocoService, { optional: true });

  readonly sales = this.salesFacade.allSales;
  readonly salesPagination = this.salesFacade.salesPagination;
  readonly salesHistorySummary = this.salesFacade.salesHistorySummary;
  readonly offlineQueueCounts = this.offlineSalesQueueSync.visibleCounts;
  readonly hasOfflineQueueStatus = computed(() => this.offlineQueueCounts().totalVisible > 0);
  readonly offlineReviewSales = this.offlineSalesQueueSync.reviewSales;
  readonly maxShownMismatches = 5;
  readonly reviewReasonKey = offlineReviewReasonKey;
  readonly isRetryingOfflineQueue = signal(false);
  readonly tableSales = computed(() => [...this.sales()]);
  readonly isLoading = this.salesFacade.loadingSales;
  readonly localizedError =
    this.salesFacade.localizedError ?? signal<LocalizedError | undefined>(undefined);
  readonly serverError = this.salesFacade.errorMessage;
  readonly showDetailOverlay = signal(false);
  readonly viewingSaleId = signal<string | null>(null);

  readonly fromDate = signal<Date>(this.getDefaultFromDate());
  readonly toDate = signal<Date>(this.getDefaultToDate());
  readonly fromDateValue = computed(() => formatLocalIsoDate(this.fromDate()));
  readonly toDateValue = computed(() => formatLocalIsoDate(this.toDate()));
  readonly statusFilter = signal<SaleHistoryStatus | 'all'>('all');
  readonly searchValue = signal('');
  readonly reportLevel = signal<'summary' | 'lineItems'>('summary');
  readonly pageNumber = signal(this.salesFacade.salesPagination().pageNumber || 1);
  readonly pageSize = signal(Math.max(this.salesFacade.salesPagination().pageSize, 20));

  readonly skeletonRows = [1, 2, 3, 4, 5];
  readonly pageSizeOptions = [
    { label: '10', value: 10 },
    { label: '20', value: 20 },
    { label: '50', value: 50 },
  ];
  readonly reportLevelOptions = [
    { label: 'sales.history.reportLevel.summary', value: 'summary' as const },
    { label: 'sales.history.reportLevel.lineItems', value: 'lineItems' as const },
  ];
  readonly statusFilterOptions = [
    { label: 'sales.history.status.all', value: 'all' as const },
    { label: 'sales.history.status.paid', value: 'paid' as const },
    { label: 'sales.history.status.partiallyPaid', value: 'partiallyPaid' as const },
    { label: 'sales.history.status.refunded', value: 'refunded' as const },
    { label: 'sales.history.status.cancelled', value: 'cancelled' as const },
    { label: 'sales.history.status.unknown', value: 'unknown' as const },
  ];

  private readonly debouncedSearch = signal('');
  private readonly lastAppliedFilterKey = signal('');

  readonly totalPages = computed(() =>
    Math.max(1, Math.ceil(this.salesPagination().totalCount / Math.max(1, this.pageSize()))),
  );

  readonly rangeStart = computed(() => {
    const { totalCount, pageNumber, pageSize } = this.salesPagination();
    return totalCount === 0 ? 0 : (pageNumber - 1) * pageSize + 1;
  });

  readonly rangeEnd = computed(() => {
    const { totalCount, pageNumber, pageSize } = this.salesPagination();
    return totalCount === 0 ? 0 : Math.min(totalCount, pageNumber * pageSize);
  });

  readonly paginationItems = computed(() =>
    this.getPaginationItems(this.totalPages(), this.pageNumber()),
  );

  constructor() {
    this.registerScreenShortcuts();
    this.setupEffects();
    void this.offlineSalesQueueSync
      .cleanupSyncedRecords()
      .then(() => this.offlineSalesQueueSync.refreshActiveStatusCounts());
  }

  paymentMethodLabelKey(method: number): string {
    const label = getPaymentMethodLabel(method).toLowerCase();
    return ['cash', 'upi', 'card', 'credit'].includes(label)
      ? `sales.newSale.paymentMethods.${label}`
      : 'shops.unknown';
  }

  paymentMethodSeverity(method: number): 'success' | 'info' | 'warn' | 'danger' | 'secondary' {
    return getPaymentMethodSeverity(method);
  }

  paymentMethodTone(method: number): IbTagTone {
    const sev = getPaymentMethodSeverity(method);
    return sev === 'secondary' ? 'neutral' : sev;
  }

  statusLabelKey(status: SaleHistoryStatus): string {
    switch (status) {
      case 'cancelled':
        return 'sales.history.status.cancelled';
      case 'paid':
        return 'sales.history.status.paid';
      case 'partiallyPaid':
        return 'sales.history.status.partiallyPaid';
      case 'refunded':
      case 'returned':
        return 'sales.history.status.refunded';
      case 'unknown':
      default:
        return 'sales.history.status.unknown';
    }
  }

  statusSeverity(status: SaleHistoryStatus): 'success' | 'warn' | 'danger' | 'secondary' {
    switch (status) {
      case 'paid':
        return 'success';
      case 'partiallyPaid':
        return 'warn';
      case 'refunded':
      case 'returned':
        return 'danger';
      case 'unknown':
      default:
        return 'secondary';
    }
  }

  statusTone(status: SaleHistoryStatus): IbTagTone {
    const sev = this.statusSeverity(status);
    return sev === 'secondary' ? 'neutral' : sev;
  }

  onFromDateChange(value: string): void {
    const parsed = this.parseLocalDate(value, false);
    if (parsed) {
      this.fromDate.set(parsed);
    }
  }

  onToDateChange(value: string): void {
    const parsed = this.parseLocalDate(value, true);
    if (parsed) {
      this.toDate.set(parsed);
    }
  }

  onPageChange(nextPage: number): void {
    this.pageNumber.set(Math.min(Math.max(1, nextPage), this.totalPages()));
  }

  refreshAfterCancellation(): void {
    this.salesFacade.loadSales(this.buildQueryParams());
  }

  clearFilters(): void {
    this.fromDate.set(this.getDefaultFromDate());
    this.toDate.set(this.getDefaultToDate());
    this.statusFilter.set('all');
    this.searchValue.set('');
    this.debouncedSearch.set('');
    this.reportLevel.set('summary');
    this.pageNumber.set(1);
    this.pageSize.set(20);
  }

  onViewSale(sale: SaleListItemDto): void {
    this.viewingSaleId.set(sale.saleId);
    this.salesFacade.loadSaleDetail(sale.saleId);
    this.showDetailOverlay.set(true);
  }

  onCloseDetail(): void {
    this.showDetailOverlay.set(false);
    this.viewingSaleId.set(null);
    this.salesFacade.clearSaleDetail();
  }

  mismatchValue(value: number | null): string {
    return value === null ? '—' : String(value);
  }

  onRetryOfflineQueue(): void {
    if (this.isRetryingOfflineQueue()) {
      return;
    }
    this.isRetryingOfflineQueue.set(true);
    void this.offlineSalesQueueSync
      .retryActiveShop()
      .finally(() => this.isRetryingOfflineQueue.set(false));
  }

  private t(key: string): string {
    return this.transloco?.translate(key) ?? key;
  }

  private registerScreenShortcuts(): void {
    if (!this.shortcuts) {
      return;
    }
    const group = this.t('shell.shortcutGroups.screen');
    this.shortcuts.registerMany(
      [
        {
          id: 'sales-focus-search',
          keys: '/',
          displayKeys: ['/'],
          label: this.t('sales.history.controls.searchPlaceholder'),
          group,
          run: () => {
            const input = this.element.nativeElement.querySelector<HTMLInputElement>(
              '.search-field input',
            );
            input?.focus();
            input?.select();
          },
        },
        {
          id: 'sales-refresh',
          keys: 'R',
          displayKeys: ['R'],
          label: this.t('sales.offlineReconciliation.refresh'),
          group,
          run: () => this.refreshAfterCancellation(),
        },
        {
          id: 'sales-new',
          keys: 'N',
          displayKeys: ['N'],
          label: this.t('shell.newSale'),
          group,
          run: () => void this.router.navigateByUrl('/sales/new'),
        },
      ],
      this.destroyRef,
    );
  }

  private setupEffects(): void {
    effect((onCleanup) => {
      const search = this.searchValue().trim();
      const handle = setTimeout(() => this.debouncedSearch.set(search), 300);
      onCleanup(() => clearTimeout(handle));
    });

    effect(() => {
      if (this.isLoading() || this.serverError()) {
        return;
      }
      const { pageNumber: storePage, pageSize: storeSize } = this.salesPagination();
      if (storePage && storePage !== untracked(() => this.pageNumber())) {
        untracked(() => this.pageNumber.set(storePage));
      }
      if (storeSize > 0 && storeSize !== untracked(() => this.pageSize())) {
        untracked(() => this.pageSize.set(storeSize));
      }
    });

    effect(() => {
      const filterKey = this.getFilterKey();
      if (filterKey === this.lastAppliedFilterKey()) {
        return;
      }
      this.lastAppliedFilterKey.set(filterKey);
      if (this.pageNumber() !== 1) {
        this.pageNumber.set(1);
      }
    });

    effect(() => {
      this.salesFacade.loadSales(this.buildQueryParams());
    });
  }

  private buildQueryParams(): SalesHistoryQueryParams {
    const status = this.statusFilter();
    return {
      from: formatLocalIsoDate(this.fromDate()),
      to: formatLocalIsoDate(this.toDate()),
      search: this.debouncedSearch() || undefined,
      status: status === 'all' ? undefined : status,
      page: this.pageNumber(),
      pageSize: this.pageSize(),
    };
  }

  private getFilterKey(): string {
    return [
      formatLocalIsoDate(this.fromDate()),
      formatLocalIsoDate(this.toDate()),
      this.statusFilter(),
      this.debouncedSearch(),
      this.pageSize(),
    ].join('|');
  }

  private parseLocalDate(value: string, endOfDay: boolean): Date | null {
    const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value?.trim() ?? '');
    if (!match) {
      return null;
    }
    const year = Number(match[1]);
    const month = Number(match[2]) - 1;
    const day = Number(match[3]);
    return endOfDay
      ? new Date(year, month, day, 23, 59, 59, 999)
      : new Date(year, month, day, 0, 0, 0, 0);
  }

  private getDefaultFromDate(): Date {
    const date = new Date();
    date.setDate(date.getDate() - 30);
    date.setHours(0, 0, 0, 0);
    return date;
  }

  private getDefaultToDate(): Date {
    const date = new Date();
    date.setHours(23, 59, 59, 999);
    return date;
  }

  private getPaginationItems(
    totalPages: number,
    currentPage: number,
  ): ReadonlyArray<number | 'ellipsis'> {
    if (totalPages <= 7) {
      return Array.from({ length: totalPages }, (_, i) => i + 1);
    }
    const items: Array<number | 'ellipsis'> = [];
    const pushUnique = (value: number | 'ellipsis') => {
      if (items.length === 0 || items[items.length - 1] !== value) {
        items.push(value);
      }
    };
    pushUnique(1);
    const start = Math.max(2, currentPage - 1);
    const end = Math.min(totalPages - 1, currentPage + 1);
    if (start > 2) {
      pushUnique('ellipsis');
    }
    for (let p = start; p <= end; p++) {
      pushUnique(p);
    }
    if (end < totalPages - 1) {
      pushUnique('ellipsis');
    }
    pushUnique(totalPages);
    return items;
  }
}
