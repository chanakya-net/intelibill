import { DecimalPipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { IbButtonDirective, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { finalize } from 'rxjs';

import type { GstSupplyClass } from '../../../../shared/gst/gst-supply-class';
import type {
  ApproveSellableResultDto,
  GstCataloguePricePolicy,
  PendingGstItemDto,
  PendingGstServiceDto,
} from '../../services/gst-catalogue-preparation.models';
import { GstCataloguePreparationService } from '../../services/gst-catalogue-preparation.service';

export interface SingleReviewPreFill {
  readonly hsnCode: string | null;
  readonly supplyClass: GstSupplyClass | null;
  readonly taxRatePercent: number | null;
}

@Component({
  selector: 'app-gst-single-sellable-review',
  standalone: true,
  imports: [DecimalPipe, ReactiveFormsModule, IbButtonDirective, IbErrorBannerComponent, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="ib-card p-5 grid gap-4" [formGroup]="form">
      <div class="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h3 class="ib-panel__title">{{ titleName() }}</h3>
          <p class="ib-field__hint">{{ 'shops.gstPreparation.review.subtitle' | transloco }}</p>
        </div>
        <button ibButton variant="ghost" size="sm" type="button" (click)="cancelled.emit()">
          {{ 'common.cancel' | transloco }}
        </button>
      </div>

      <div class="ib-form-grid">
        <div class="ib-field">
          <label for="gst-review-hsn">{{ 'shops.gstPreparation.review.hsnSacLabel' | transloco }}</label>
          <input id="gst-review-hsn" type="text" class="ib-input ib-num" formControlName="hsnCode" maxlength="8" />
        </div>

        <div class="ib-field">
          <label for="gst-review-supply-class">{{ 'shops.gstPreparation.review.supplyClassLabel' | transloco }}</label>
          <select id="gst-review-supply-class" class="ib-select" formControlName="supplyClass">
            <option value="Taxable">{{ 'gst.supplyClass.taxable' | transloco }}</option>
            <option value="NilRated">{{ 'gst.supplyClass.nilRated' | transloco }}</option>
            <option value="Exempt">{{ 'gst.supplyClass.exempt' | transloco }}</option>
            <option value="NonGst">{{ 'gst.supplyClass.nonGst' | transloco }}</option>
          </select>
        </div>

        <div class="ib-field">
          <label for="gst-review-rate">{{ 'shops.gstPreparation.review.taxRateLabel' | transloco }}</label>
          <input id="gst-review-rate" type="number" step="0.01" min="0" max="100"
            class="ib-input ib-num" formControlName="taxRatePercent" />
        </div>

        <div class="ib-field">
          <label for="gst-review-price-policy">{{ 'shops.gstPreparation.review.pricePolicyLabel' | transloco }}</label>
          <select id="gst-review-price-policy" class="ib-select" formControlName="pricePolicy">
            <option value="KeepSellingPrice">{{ 'shops.gstPreparation.pricePolicy.keepSellingPrice' | transloco }}</option>
            <option value="AddGstToSellingPrice">{{ 'shops.gstPreparation.pricePolicy.addGstToSellingPrice' | transloco }}</option>
          </select>
        </div>
      </div>

      @if (sampleCurrentPrice() !== null) {
        <div class="ib-surface-muted rounded-lg p-3 text-sm flex flex-wrap gap-6">
          <div>
            <span class="text-[var(--ib-text-muted)]">{{ 'shops.gstPreparation.review.currentCustomerPrice' | transloco }}</span>
            <strong class="ml-2 ib-num">{{ sampleCurrentPrice() | number: '1.2-2' }}</strong>
          </div>
          <div>
            <span class="text-[var(--ib-text-muted)]">{{ 'shops.gstPreparation.review.newCustomerPrice' | transloco }}</span>
            <strong class="ml-2 ib-num">{{ projectedCustomerPrice() | number: '1.2-2' }}</strong>
          </div>
        </div>
      }

      @if (errorKey()) {
        <ib-error-banner [message]="errorKey() | transloco" />
      }

      <div class="flex justify-end gap-2 pt-2 border-t border-[var(--ib-border)]">
        <button ibButton variant="secondary" type="button" (click)="cancelled.emit()">
          {{ 'common.cancel' | transloco }}
        </button>
        <button ibButton variant="primary" type="button" [loading]="submitting()" [disabled]="submitting()" (click)="onSubmit()">
          {{ 'shops.gstPreparation.review.approveAction' | transloco }}
        </button>
      </div>
    </section>
  `,
})
export class GstSingleSellableReviewComponent {
  private readonly fb = inject(FormBuilder);
  private readonly service = inject(GstCataloguePreparationService);
  private readonly destroyRef = inject(DestroyRef);

  readonly shopId = input.required<string>();
  readonly activationRevision = input.required<number>();
  readonly item = input<PendingGstItemDto | null>(null);
  readonly serviceTarget = input<PendingGstServiceDto | null>(null);
  readonly prefill = input<SingleReviewPreFill | null>(null);

  readonly approved = output<ApproveSellableResultDto>();
  readonly cancelled = output<void>();

  readonly submitting = signal(false);
  readonly errorKey = signal('');
  readonly selectedRate = signal(0);
  readonly selectedPolicy = signal<GstCataloguePricePolicy>('KeepSellingPrice');

  readonly form = this.fb.nonNullable.group({
    hsnCode: [''],
    supplyClass: ['Taxable' as GstSupplyClass, Validators.required],
    taxRatePercent: [0, [Validators.min(0), Validators.max(100)]],
    pricePolicy: ['KeepSellingPrice' as GstCataloguePricePolicy, Validators.required],
  });

  readonly titleName = computed(() => this.item()?.name ?? this.serviceTarget()?.name ?? '');
  readonly sampleCurrentPrice = computed(() => {
    const goods = this.item();
    if (goods) {
      return goods.lots.length > 0 ? goods.lots[0].salesPrice : null;
    }
    return this.serviceTarget()?.price ?? null;
  });
  readonly projectedCustomerPrice = computed(() => {
    const base = this.sampleCurrentPrice();
    if (base === null) return 0;
    if (this.selectedPolicy() === 'KeepSellingPrice') return base;
    const rate = Math.max(0, Number(this.selectedRate()) || 0);
    return Math.round(base * (1 + rate / 100) * 100) / 100;
  });

  constructor() {
    this.form.controls.taxRatePercent.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((rate) => this.selectedRate.set(Number(rate) || 0));
    this.form.controls.pricePolicy.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((policy) => this.selectedPolicy.set(policy));

    effect(() => {
      const goods = this.item();
      const svc = this.serviceTarget();
      const hint = this.prefill();
      const hsnCode = this.suggestedHsnCode(hint, goods, svc);
      const supplyClass = hint?.supplyClass ?? goods?.supplyClass ?? svc?.supplyClass ?? 'Taxable';
      const rate = hint?.taxRatePercent ?? goods?.defaultTaxRatePercent ?? svc?.taxRatePercent ?? 0;
      this.errorKey.set('');
      this.selectedRate.set(rate);
      this.selectedPolicy.set('KeepSellingPrice');
      this.form.reset(
        { hsnCode, supplyClass, taxRatePercent: rate, pricePolicy: 'KeepSellingPrice' },
        { emitEvent: false },
      );
    });
  }

  private suggestedHsnCode(hint: SingleReviewPreFill | null, goods: PendingGstItemDto | null, svc: PendingGstServiceDto | null) {
    return hint?.hsnCode ?? goods?.hsnCode ?? svc?.hsnCode ?? '';
  }

  onSubmit(): void {
    if (this.submitting() || this.form.invalid) return;
    const value = this.form.getRawValue();
    const rate = Number(value.taxRatePercent) || 0;
    const hsnCode = value.hsnCode.trim() || null;
    this.submitting.set(true);
    this.errorKey.set('');

    const goods = this.item();
    if (goods) {
      this.service
        .approveItem(this.shopId(), goods.itemId, {
          expectedItemVersion: goods.version,
          expectedActivationRevision: this.activationRevision(),
          hsnCode,
          supplyClass: value.supplyClass,
          defaultTaxRatePercent: rate,
          pricePolicy: value.pricePolicy,
          lotOverrides: goods.lots.map((lot) => ({
            batchId: lot.batchId,
            expectedBatchVersion: lot.version,
            taxRatePercent: rate,
            pricePolicy: value.pricePolicy,
          })),
        })
        .pipe(
          takeUntilDestroyed(this.destroyRef),
          finalize(() => this.submitting.set(false)),
        )
        .subscribe({
          next: (res) => this.approved.emit(res),
          error: (err) => this.errorKey.set(mapApprovalError(err?.error?.code)),
        });
      return;
    }

    const svc = this.serviceTarget();
    if (!svc) {
      this.submitting.set(false);
      return;
    }

    this.service
      .approveService(this.shopId(), svc.serviceId, {
        expectedServiceVersion: svc.version,
        expectedActivationRevision: this.activationRevision(),
        hsnCode,
        supplyClass: value.supplyClass,
        taxRatePercent: rate,
        pricePolicy: value.pricePolicy,
      })
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.submitting.set(false)),
      )
      .subscribe({
        next: (res) => this.approved.emit(res),
        error: (err) => this.errorKey.set(mapApprovalError(err?.error?.code)),
      });
  }
}

function mapApprovalError(code: unknown): string {
  switch (code) {
    case 'GstApproval.SellableVersionConflict':
      return 'errors.gstPreparation.staleVersion';
    case 'GstApproval.ActivationRevisionMismatch':
      return 'errors.sales.taxProfileChanged';
    case 'GstApproval.SupplyClassRequiredForZeroRate':
      return 'errors.gstPreparation.zeroRateTreatmentRequired';
    case 'GstApproval.HsnInsufficientDigits':
      return 'errors.gstPreparation.hsnDigitsInsufficient';
    default:
      return 'errors.gstPreparation.approvalFailed';
  }
}
