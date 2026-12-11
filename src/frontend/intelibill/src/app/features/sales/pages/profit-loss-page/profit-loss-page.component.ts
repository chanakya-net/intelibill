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
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import {
  IbButtonDirective,
  IbKbdComponent,
  IbShortcutRegistryService,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  LucideChevronLeft,
  LucideChevronRight,
  LucideInfo,
  LucideRefreshCw,
  LucideSearch,
  LucideTrendingUp,
  LucideUpload,
  LucideX,
} from '@lucide/angular';

import { ApiErrorMessageService } from '../../../../core/i18n/api-error-message.service';
import { createExportOperationKey } from '../../../../core/notifications/export-job-retry.util';
import { ExportJobsNotificationSource } from '../../../../core/notifications/export-jobs-notification.source';
import { PageSkeletonComponent } from '../../../../shared/components/page-skeleton/page-skeleton.component';
import { formatLocalIsoDate } from '../../../../shared/utils/date-time.util';
import type {
  ProfitLossReportItemDto,
  ProfitLossReportQueryParams,
  ProfitLossReportRowType,
  ProfitLossReportTypeFilter,
} from '../../services/sale.models';
import { SalesFacade } from '../../state/sales.facade';

@Component({
  selector: 'app-profit-loss-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CommonModule,
    FormsModule,
    IbButtonDirective,
    IbKbdComponent,
    IbTagComponent,
    LucideChevronLeft,
    LucideChevronRight,
    LucideInfo,
    LucideRefreshCw,
    LucideSearch,
    LucideTrendingUp,
    LucideUpload,
    LucideX,
    PageSkeletonComponent,
    TranslocoPipe,
  ],
  templateUrl: './profit-loss-page.component.html',
  styleUrl: './profit-loss-page.component.scss',
})
export class ProfitLossPageComponent {
  private readonly transloco = inject(TranslocoService);
  private readonly salesFacade = inject(SalesFacade);
  private readonly exportJobs = inject(ExportJobsNotificationSource);
  private readonly apiErrors = inject(ApiErrorMessageService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly shortcuts = inject(IbShortcutRegistryService, { optional: true });

  readonly report = this.salesFacade.profitLossItems;
  readonly summary = this.salesFacade.profitLossSummary;
  readonly pagination = this.salesFacade.profitLossPagination;
  readonly tableData = computed(() => [...this.report()]);
  readonly searchValue = signal('');
  readonly fromDate = signal<Date>(this.getDefaultFromDate());
  readonly toDate = signal<Date>(this.getDefaultToDate());
  readonly fromDateValue = computed(() => formatLocalIsoDate(this.fromDate()));
  readonly toDateValue = computed(() => formatLocalIsoDate(this.toDate()));
  readonly typeFilter = signal<ProfitLossReportTypeFilter>('all');
  readonly pageNumber = signal(this.pagination().pageNumber || 1);
  readonly pageSize = signal(this.getDefaultPageSize(this.pagination().pageSize));
  readonly debouncedSearch = signal('');
  readonly isLoading = this.salesFacade.loadingProfitLossReport;
  readonly isExporting = signal(false);
  readonly serverError = this.salesFacade.errorMessage;
  readonly exportError = signal('');
  readonly showEconomicsNotes = signal(false);
  readonly loadingRows = [1, 2, 3, 4, 5];
  private readonly lastAppliedFilterKey = signal('');

  toggleEconomicsNotes(): void {
    this.showEconomicsNotes.update((open) => !open);
  }

  readonly typeFilterOptions = [
    { label: 'sales.profitLoss.filters.type.all', value: 'all' as const },
    { label: 'sales.profitLoss.filters.type.sale', value: 'sale' as const },
    { label: 'sales.profitLoss.filters.type.saleReturn', value: 'saleReturn' as const },
    {
      label: 'sales.profitLoss.filters.type.saleCancellation',
      value: 'saleCancellation' as const,
    },
    {
      label: 'sales.profitLoss.filters.type.inventoryAdjustment',
      value: 'inventoryAdjustment' as const,
    },
  ];

  readonly pageSizeOptions = [
    { label: '10', value: 10 },
    { label: '20', value: 20 },
    { label: '50', value: 50 },
  ];

  readonly economics = computed(() => this.summary()?.economics ?? null);
  readonly kpiCards = [
    {
      label: 'sales.profitLoss.economics.netSales',
      value: () => this.economics()?.netSalesExcludingTax ?? null,
      currency: true,
      tone: 'amber',
    },
    {
      label: 'sales.profitLoss.economics.cogs',
      value: () => this.economics()?.cogs ?? null,
      currency: true,
      tone: 'terracotta',
    },
    {
      label: 'sales.profitLoss.economics.stockLoss',
      value: () => this.economics()?.stockLoss ?? null,
      currency: true,
      tone: 'terracotta',
    },
    {
      label: 'sales.profitLoss.economics.trading',
      value: () => this.economics()?.grossTradingProfit ?? null,
      currency: true,
      tone: 'sage',
    },
    {
      label: 'sales.profitLoss.economics.opex',
      value: () => this.economics()?.operatingExpenses ?? null,
      currency: true,
      tone: 'amber',
    },
    {
      label: 'sales.profitLoss.economics.operating',
      value: () => this.economics()?.operatingProfit ?? null,
      currency: true,
      tone: 'sage',
    },
    {
      label: 'sales.profitLoss.economics.margin',
      value: () => this.economics()?.grossMarginPercent ?? null,
      percent: true,
      tone: 'ink',
    },
    {
      label: 'sales.profitLoss.economics.markup',
      value: () => this.economics()?.markupPercent ?? null,
      percent: true,
      tone: 'ink',
    },
  ];

  readonly totalPages = computed(() =>
    Math.max(1, Math.ceil(this.pagination().totalCount / Math.max(1, this.pageSize()))),
  );

  readonly rangeStart = computed(() => {
    const { totalCount, pageNumber, pageSize } = this.pagination();
    return totalCount === 0 ? 0 : (pageNumber - 1) * pageSize + 1;
  });

  readonly rangeEnd = computed(() => {
    const { totalCount, pageNumber, pageSize } = this.pagination();
    return totalCount === 0 ? 0 : Math.min(totalCount, pageNumber * pageSize);
  });

  readonly paginationItems = computed(() => this.getPaginationItems(this.totalPages(), this.pageNumber()));

  constructor() {
    this.registerScreenShortcuts();
    this.setupEffects();
  }

  totalAmount(value: number | null | undefined): string {
    if (value == null) {
      return this.transloco.translate('sales.profitLoss.economics.notAvailable');
    }
    const sign = value < 0 ? '-' : '';
    const amount = Math.abs(value).toLocaleString('en-IN', {
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    });
    return `${sign}₹${amount}`;
  }

  formatMarginPercent(value: number | null | undefined): string {
    if (value == null) {
      return this.transloco.translate('sales.profitLoss.economics.notAvailable');
    }
    return `${value.toLocaleString('en-IN', { minimumFractionDigits: 1, maximumFractionDigits: 1 })}%`;
  }

  getKpiValue(kpi: { value: () => number | null; currency?: boolean; percent?: boolean }): string {
    const value = kpi.value();
    if (value == null) {
      return this.transloco.translate('sales.profitLoss.economics.notAvailable');
    }
    return kpi.percent ? this.formatMarginPercent(value) : this.totalAmount(value);
  }

  getProfitSeverity(amount: number): 'success' | 'danger' {
    return amount >= 0 ? 'success' : 'danger';
  }

  getTypeBadgeSeverity(
    rowType: ProfitLossReportItemDto['rowType'],
  ): 'success' | 'info' | 'warn' | 'danger' | 'secondary' {
    switch (rowType) {
      case 'Sale':
        return 'success';
      case 'SaleReturn':
        return 'warn';
      case 'InventoryAdjustment':
        return 'secondary';
      default:
        return 'info';
    }
  }

  getTypeBadgeTone(rowType: ProfitLossReportItemDto['rowType']): IbTagTone {
    const sev = this.getTypeBadgeSeverity(rowType);
    return sev === 'secondary' ? 'neutral' : sev;
  }

  getRowTypeTranslationKey(rowType: ProfitLossReportRowType): string {
    return `sales.profitLoss.rowTypes.${rowType}`;
  }

  getPartyFallbackTranslationKey(item: ProfitLossReportItemDto): string {
    return item.rowType === 'InventoryAdjustment'
      ? 'sales.profitLoss.adjustmentParty'
      : 'sales.history.walkIn';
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

  refreshReport(): void {
    this.salesFacade.loadProfitLossReport(this.buildQueryParams());
  }

  onPageChange(nextPage: number): void {
    this.pageNumber.set(Math.min(Math.max(1, nextPage), this.totalPages()));
  }

  onPageSizeChange(nextPageSize: number): void {
    this.pageSize.set(this.getDefaultPageSize(nextPageSize));
  }

  clearFilters(): void {
    this.fromDate.set(this.getDefaultFromDate());
    this.toDate.set(this.getDefaultToDate());
    this.typeFilter.set('all');
    this.searchValue.set('');
    this.debouncedSearch.set('');
    this.pageNumber.set(1);
    this.pageSize.set(20);
  }

  onExport(): void {
    if (this.isExporting()) {
      return;
    }

    this.exportError.set('');
    const params = this.buildExportParams();
    this.isExporting.set(true);

    this.exportJobs
      .enqueue({
        operationKey: createExportOperationKey(),
        kind: 'ProfitLoss',
        parameters: params,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.isExporting.set(false);
        },
        error: (error: unknown) => {
          this.isExporting.set(false);
          const { messageKey } = this.apiErrors.resolve(error, {
            fallbackKey: 'sales.profitLoss.errors.exportFailed',
          });
          this.exportError.set(messageKey);
        },
      });
  }

  private registerScreenShortcuts(): void {
    if (!this.shortcuts) {
      return;
    }
    const group = this.transloco.translate('shell.shortcutGroups.screen');
    this.shortcuts.registerMany(
      [
        {
          id: 'profit-loss-focus-search',
          keys: '/',
          displayKeys: ['/'],
          label: this.transloco.translate('sales.profitLoss.controls.searchPlaceholder'),
          group,
          run: () => {
            const input = this.element.nativeElement.querySelector<HTMLInputElement>('.search-field input');
            input?.focus();
            input?.select();
          },
        },
        {
          id: 'profit-loss-refresh',
          keys: 'R',
          displayKeys: ['R'],
          label: this.transloco.translate('sales.offlineReconciliation.refresh'),
          group,
          run: () => this.refreshReport(),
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
      const normalizedSize = this.getDefaultPageSize(this.pagination().pageSize);
      if (normalizedSize !== this.pageSize()) {
        untracked(() => this.pageSize.set(normalizedSize));
      }
    });

    effect(() => {
      const filterKey = this.getFilterKey();
      if (filterKey === this.lastAppliedFilterKey()) {
        return;
      }
      untracked(() => this.lastAppliedFilterKey.set(filterKey));
      if (this.pageNumber() !== 1) {
        untracked(() => this.pageNumber.set(1));
      }
    });

    effect(() => {
      this.salesFacade.loadProfitLossReport(this.buildQueryParams());
    });
  }

  private buildQueryParams(): ProfitLossReportQueryParams {
    const type = this.typeFilter();
    return {
      from: formatLocalIsoDate(this.fromDate()),
      to: formatLocalIsoDate(this.toDate()),
      type: type === 'all' ? undefined : type,
      search: this.debouncedSearch() || undefined,
      page: this.pageNumber(),
      pageSize: this.pageSize(),
    };
  }

  private buildExportParams() {
    const type = this.typeFilter();
    return {
      from: formatLocalIsoDate(this.fromDate()),
      to: formatLocalIsoDate(this.toDate()),
      type: type === 'all' ? undefined : type,
      search: this.debouncedSearch() || undefined,
      format: 'xlsx' as const,
    };
  }

  private getFilterKey(): string {
    return [
      formatLocalIsoDate(this.fromDate()),
      formatLocalIsoDate(this.toDate()),
      this.typeFilter(),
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
    return endOfDay ? new Date(year, month, day, 23, 59, 59, 999) : new Date(year, month, day, 0, 0, 0, 0);
  }

  private getDefaultFromDate(): Date {
    const date = new Date();
    date.setDate(date.getDate() - 6);
    date.setHours(0, 0, 0, 0);
    return date;
  }

  private getDefaultToDate(): Date {
    const date = new Date();
    date.setHours(23, 59, 59, 999);
    return date;
  }

  private getDefaultPageSize(value: number): number {
    return Math.max(1, value || 20);
  }

  private getPaginationItems(totalPages: number, currentPage: number): ReadonlyArray<number | 'ellipsis'> {
    if (totalPages <= 7) {
      return Array.from({ length: totalPages }, (_, index) => index + 1);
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
    for (let p = start; p <= end; p += 1) {
      pushUnique(p);
    }
    if (end < totalPages - 1) {
      pushUnique('ellipsis');
    }
    pushUnique(totalPages);
    return items;
  }
}
