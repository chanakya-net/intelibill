import { DecimalPipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  effect,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { IbButtonDirective, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { finalize } from 'rxjs';

import type {
  BulkGstApplyPreviewDto,
  BulkGstApplyResultDto,
  GstCataloguePricePolicy,
} from '../../services/gst-catalogue-preparation.models';
import { GstCataloguePreparationService } from '../../services/gst-catalogue-preparation.service';

@Component({
  selector: 'app-gst-bulk-apply-panel',
  standalone: true,
  imports: [DecimalPipe, IbButtonDirective, IbErrorBannerComponent, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="ib-card p-5 grid gap-4">
      <div class="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h3 class="ib-panel__title">{{ 'shops.gstPreparation.bulk.title' | transloco }}</h3>
          <p class="ib-field__hint">{{ 'shops.gstPreparation.bulk.description' | transloco }}</p>
        </div>
        <button ibButton variant="ghost" size="sm" type="button" (click)="closed.emit()">
          {{ 'common.cancel' | transloco }}
        </button>
      </div>

      <div class="ib-field max-w-md">
        <label for="bulk-price-policy">{{ 'shops.gstPreparation.review.pricePolicyLabel' | transloco }}</label>
        <select
          id="bulk-price-policy"
          class="ib-select"
          [value]="pricePolicy()"
          (change)="onPricePolicySelection($event)"
        >
          <option value="KeepSellingPrice">{{ 'shops.gstPreparation.pricePolicy.keepSellingPrice' | transloco }}</option>
          <option value="AddGstToSellingPrice">{{ 'shops.gstPreparation.pricePolicy.addGstToSellingPrice' | transloco }}</option>
        </select>
      </div>

      @if (errorKey()) {
        <ib-error-banner [message]="errorKey() | transloco" />
      }

      @if (loadingPreview()) {
        <p class="ib-field__hint">{{ 'shops.gstPreparation.bulk.loadingPreview' | transloco }}</p>
      } @else if (preview(); as summary) {
        <div class="grid grid-cols-1 sm:grid-cols-3 gap-3 text-sm">
          <div class="ib-surface-muted rounded-lg p-3">
            <span class="text-[var(--ib-text-muted)]">{{ 'shops.gstPreparation.bulk.selectedCount' | transloco }}</span>
            <p class="text-lg font-semibold ib-num">{{ summary.selectedCount }}</p>
          </div>
          <div class="ib-surface-muted rounded-lg p-3">
            <span class="text-[var(--ib-text-muted)]">{{ 'shops.gstPreparation.bulk.staleCount' | transloco }}</span>
            <p class="text-lg font-semibold ib-num">{{ summary.staleCount }}</p>
          </div>
          <div class="ib-surface-muted rounded-lg p-3">
            <span class="text-[var(--ib-text-muted)]">{{ 'shops.gstPreparation.bulk.revalidationCount' | transloco }}</span>
            <p class="text-lg font-semibold ib-num">{{ summary.revalidationRequiredCount }}</p>
          </div>
        </div>

        @if (summary.samples.length > 0) {
          <div class="overflow-x-auto">
            <table class="ib-table w-full text-sm">
              <thead>
                <tr>
                  <th>{{ 'shops.gstPreparation.columns.sellable' | transloco }}</th>
                  <th>{{ 'shops.gstPreparation.columns.proposed' | transloco }}</th>
                  <th>{{ 'shops.gstPreparation.review.currentCustomerPrice' | transloco }}</th>
                  <th>{{ 'shops.gstPreparation.review.newCustomerPrice' | transloco }}</th>
                </tr>
              </thead>
              <tbody>
                @for (sample of summary.samples; track sample.rowId) {
                  <tr>
                    <td>{{ sample.displayName }}</td>
                    <td class="ib-num">{{ sample.proposedHsnCode || '-' }} ({{ sample.proposedTaxRatePercent }}%)</td>
                    <td class="ib-num">{{ sample.currentSellingPrice !== null ? (sample.currentSellingPrice | number: '1.2-2') : '-' }}</td>
                    <td class="ib-num">{{ sample.proposedFinalPrice !== null ? (sample.proposedFinalPrice | number: '1.2-2') : '-' }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }

        <div class="flex justify-end gap-2 pt-2 border-t border-[var(--ib-border)]">
          <button ibButton variant="secondary" type="button" (click)="closed.emit()">
            {{ 'common.cancel' | transloco }}
          </button>
          <button
            ibButton
            variant="primary"
            type="button"
            [loading]="applying()"
            [disabled]="applying() || summary.selectedCount === 0"
            (click)="onConfirmApply(summary)"
          >
            {{ 'shops.gstPreparation.bulk.confirmApply' | transloco }}
          </button>
        </div>
      }

      @if (result(); as outcome) {
        <div class="ib-surface-muted rounded-lg p-4 text-sm grid gap-1" role="status">
          <strong>{{ 'shops.gstPreparation.bulk.completedTitle' | transloco }}</strong>
          <p>
            {{ 'shops.gstPreparation.bulk.appliedCount' | transloco }}: <strong class="ib-num">{{ outcome.appliedCount }}</strong>,
            {{ 'shops.gstPreparation.bulk.staleCount' | transloco }}: <strong class="ib-num">{{ outcome.staleCount }}</strong>,
            {{ 'shops.gstPreparation.bulk.failedCount' | transloco }}: <strong class="ib-num">{{ outcome.failedCount }}</strong>
          </p>
        </div>
      }
    </section>
  `,
})
export class GstBulkApplyPanelComponent {
  private readonly service = inject(GstCataloguePreparationService);
  private readonly destroyRef = inject(DestroyRef);

  readonly shopId = input.required<string>();
  readonly scanId = input.required<string>();
  readonly activationRevision = input.required<number>();
  readonly excludedRowIds = input<readonly string[]>([]);

  readonly applied = output<BulkGstApplyResultDto>();
  readonly closed = output<void>();

  readonly pricePolicy = signal<GstCataloguePricePolicy>('KeepSellingPrice');
  readonly loadingPreview = signal(false);
  readonly applying = signal(false);
  readonly errorKey = signal('');
  readonly preview = signal<BulkGstApplyPreviewDto | null>(null);
  readonly result = signal<BulkGstApplyResultDto | null>(null);

  constructor() {
    effect(() => {
      const shopId = this.shopId();
      const scanId = this.scanId();
      const activationRevision = this.activationRevision();
      const excludedRowIds = this.excludedRowIds();
      const policy = this.pricePolicy();
      if (!shopId || !scanId) return;
      this.loadPreview(shopId, scanId, activationRevision, excludedRowIds, policy);
    });
  }

  onPricePolicySelection(event: Event): void {
    const select = event.target as HTMLSelectElement;
    this.onPricePolicyChange(select.value as GstCataloguePricePolicy);
  }

  onPricePolicyChange(policy: GstCataloguePricePolicy): void {
    this.pricePolicy.set(policy);
  }

  onConfirmApply(summary: BulkGstApplyPreviewDto): void {
    if (this.applying() || summary.resolvedRows.length === 0) return;
    this.applying.set(true);
    this.errorKey.set('');
    const operationKey =
      typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
        ? `gst-bulk-${crypto.randomUUID()}`
        : `gst-bulk-${Date.now()}`;

    this.service
      .executeBulkApply(this.shopId(), this.scanId(), {
        operationKey,
        activationRevision: this.activationRevision(),
        pricePolicy: this.pricePolicy(),
        rows: summary.resolvedRows,
      })
      .pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.applying.set(false)))
      .subscribe({
        next: (outcome) => {
          this.result.set(outcome);
          this.applied.emit(outcome);
        },
        error: () => this.errorKey.set('errors.gstPreparation.bulkApplyFailed'),
      });
  }

  private loadPreview(
    shopId: string,
    scanId: string,
    activationRevision: number,
    excludedRowIds: readonly string[],
    pricePolicy: GstCataloguePricePolicy,
  ): void {
    this.loadingPreview.set(true);
    this.errorKey.set('');
    this.service
      .previewBulkApply(shopId, scanId, {
        activationRevision,
        selectionMode: 'AllReady',
        pricePolicy,
        excludedRowIds,
      })
      .pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.loadingPreview.set(false)))
      .subscribe({
        next: (dto) => this.preview.set(dto),
        error: () => this.errorKey.set('errors.gstPreparation.previewFailed'),
      });
  }
}
