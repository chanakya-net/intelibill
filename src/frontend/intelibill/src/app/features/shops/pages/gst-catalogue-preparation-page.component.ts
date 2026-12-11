import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbErrorBannerComponent,
  IbPageHeaderComponent,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { finalize } from 'rxjs';

import { ShopContextService } from '../../../core/context/shop-context.service';
import { GstBulkApplyPanelComponent } from '../components/gst-preparation/gst-bulk-apply-panel.component';
import {
  GstSingleSellableReviewComponent,
  type SingleReviewPreFill,
} from '../components/gst-preparation/gst-single-sellable-review.component';
import type {
  GstCatalogueScanDetailsDto,
  GstCatalogueScanRowDto,
  GstCatalogueScanRowStatus,
  GstCatalogueScanSummaryDto,
  PendingGstApprovalSummaryDto,
  PendingGstItemDto,
  PendingGstServiceDto,
} from '../services/gst-catalogue-preparation.models';
import { GstCataloguePreparationService } from '../services/gst-catalogue-preparation.service';

@Component({
  selector: 'app-gst-catalogue-preparation-page',
  standalone: true,
  imports: [
    RouterLink,
    TranslocoPipe,
    IbButtonDirective,
    IbErrorBannerComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    GstSingleSellableReviewComponent,
    GstBulkApplyPanelComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './gst-catalogue-preparation-page.component.html',
})
export class GstCataloguePreparationPageComponent {
  private readonly service = inject(GstCataloguePreparationService);
  private readonly context = inject(ShopContextService);
  private readonly destroyRef = inject(DestroyRef);

  readonly shopId = computed(() => this.context.scope()?.shopId ?? '');
  readonly pendingSummary = signal<PendingGstApprovalSummaryDto | null>(null);
  readonly scan = signal<GstCatalogueScanSummaryDto | null>(null);
  readonly scanDetails = signal<GstCatalogueScanDetailsDto | null>(null);
  readonly statusFilter = signal<GstCatalogueScanRowStatus | ''>('');
  readonly searchTerm = signal('');
  readonly page = signal(1);
  readonly pageSize = 25;

  readonly loading = signal(false);
  readonly startingScan = signal(false);
  readonly retrying = signal(false);
  readonly errorKey = signal('');

  readonly excludedRowIds = signal<readonly string[]>([]);
  readonly showBulkPanel = signal(false);
  readonly reviewingItem = signal<PendingGstItemDto | null>(null);
  readonly reviewingService = signal<PendingGstServiceDto | null>(null);
  readonly reviewPrefill = signal<SingleReviewPreFill | null>(null);

  readonly activationRevision = computed(() => this.pendingSummary()?.taxProfileRevision ?? 0);
  readonly canApplyCommitted = computed(
    () =>
      !!this.pendingSummary()?.gstConversionRevision &&
      (this.scan()?.matchesActiveProfile ?? true),
  );
  readonly totalPages = computed(() => {
    const total = this.scanDetails()?.filteredTotalCount ?? 0;
    return Math.max(1, Math.ceil(total / this.pageSize));
  });

  constructor() {
    this.refreshAll();
  }

  refreshAll(): void {
    const id = this.shopId();
    if (!id) return;
    this.loading.set(true);
    this.errorKey.set('');

    this.service
      .getPendingApprovals(id, 200)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (summary) => this.pendingSummary.set(summary),
        error: () => this.errorKey.set('errors.gstPreparation.loadFailed'),
      });

    this.service
      .getLatestScan(id)
      .pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.loading.set(false)))
      .subscribe({
        next: (latest) => {
          this.scan.set(latest);
          if (latest) {
            this.loadScanPage(latest.scanId, this.page());
          } else {
            this.scanDetails.set(null);
          }
        },
        error: () => this.errorKey.set('errors.gstPreparation.loadFailed'),
      });
  }

  onStartScan(): void {
    const id = this.shopId();
    if (!id || this.startingScan()) return;
    this.startingScan.set(true);
    this.errorKey.set('');
    this.service
      .startOrResumeScan(id, {})
      .pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.startingScan.set(false)))
      .subscribe({
        next: (summary) => {
          this.scan.set(summary);
          this.page.set(1);
          this.loadScanPage(summary.scanId, 1);
        },
        error: () => this.errorKey.set('errors.gstPreparation.startScanFailed'),
      });
  }

  onRetryUnresolved(): void {
    const id = this.shopId();
    const scanId = this.scan()?.scanId;
    if (!id || !scanId || this.retrying()) return;
    this.retrying.set(true);
    this.service
      .retryUnresolved(id, scanId)
      .pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.retrying.set(false)))
      .subscribe({
        next: (summary) => {
          this.scan.set(summary);
          this.loadScanPage(summary.scanId, this.page());
        },
        error: () => this.errorKey.set('errors.gstPreparation.retryFailed'),
      });
  }

  onFilterChange(status: string): void {
    this.statusFilter.set(status as GstCatalogueScanRowStatus | '');
    this.page.set(1);
    const scanId = this.scan()?.scanId;
    if (scanId) this.loadScanPage(scanId, 1);
  }

  onSearchChange(term: string): void {
    this.searchTerm.set(term);
    this.page.set(1);
    const scanId = this.scan()?.scanId;
    if (scanId) this.loadScanPage(scanId, 1);
  }

  onPageChange(nextPage: number): void {
    const scanId = this.scan()?.scanId;
    if (!scanId || nextPage < 1 || nextPage > this.totalPages()) return;
    this.page.set(nextPage);
    this.loadScanPage(scanId, nextPage);
  }

  toggleRowExclusion(rowId: string): void {
    const current = this.excludedRowIds();
    this.excludedRowIds.set(
      current.includes(rowId) ? current.filter((id) => id !== rowId) : [...current, rowId],
    );
  }

  isExcluded(rowId: string): boolean {
    return this.excludedRowIds().includes(rowId);
  }

  openReviewFromRow(row: GstCatalogueScanRowDto): void {
    const pending = this.pendingSummary();
    if (!pending) return;
    this.showBulkPanel.set(false);
    this.reviewPrefill.set({
      hsnCode: row.proposedHsnCode,
      supplyClass: row.proposedSupplyClass,
      taxRatePercent: row.proposedTaxRatePercent,
    });
    if (row.sellableKind === 'Item') {
      const match = pending.items.find((i) => i.itemId === row.sellableId) ?? null;
      this.reviewingItem.set(match);
      this.reviewingService.set(null);
      if (!match) this.errorKey.set('errors.gstPreparation.loadFailed');
    } else {
      const match = pending.services.find((s) => s.serviceId === row.sellableId) ?? null;
      this.reviewingService.set(match);
      this.reviewingItem.set(null);
      if (!match) this.errorKey.set('errors.gstPreparation.loadFailed');
    }
  }

  openPendingItem(item: PendingGstItemDto): void {
    this.showBulkPanel.set(false);
    this.reviewPrefill.set(null);
    this.reviewingItem.set(item);
    this.reviewingService.set(null);
  }

  openPendingService(svc: PendingGstServiceDto): void {
    this.showBulkPanel.set(false);
    this.reviewPrefill.set(null);
    this.reviewingService.set(svc);
    this.reviewingItem.set(null);
  }

  onSingleApproved(): void {
    this.reviewingItem.set(null);
    this.reviewingService.set(null);
    this.reviewPrefill.set(null);
    this.refreshAll();
  }

  onBulkApplied(): void {
    this.excludedRowIds.set([]);
    this.refreshAll();
  }

  rowTone(status: GstCatalogueScanRowStatus): IbTagTone {
    if (status === 'Applied' || status === 'ReadyToApply') return 'success';
    if (status === 'NeedsReview' || status === 'Stale') return 'warn';
    if (status === 'FailedLookup') return 'danger';
    return 'neutral';
  }

  private loadScanPage(scanId: string, page: number): void {
    const id = this.shopId();
    if (!id) return;
    this.service
      .getScanDetails(id, scanId, {
        status: this.statusFilter(),
        search: this.searchTerm(),
        page,
        pageSize: this.pageSize,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (details) => {
          this.scan.set(details.scan);
          this.scanDetails.set(details);
        },
        error: () => this.errorKey.set('errors.gstPreparation.loadFailed'),
      });
  }
}
