import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  effect,
  inject,
  input,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { IbButtonDirective, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { finalize, type Subscription } from 'rxjs';

import {
  type OfflineCutoverStatusDto,
  type ShopDetailsDto,
  ShopService,
} from '../../services/shop.service';

@Component({
  selector: 'app-shop-offline-cutover-panel',
  standalone: true,
  imports: [DatePipe, IbButtonDirective, IbErrorBannerComponent, RouterLink, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (details()?.gstConversionRevision) {
      <section class="settings-row-card">
        <div class="settings-row-meta">
          <h2 class="ib-panel__title">{{ 'shops.gstPreparation.settingsCardTitle' | transloco }}</h2>
          <p class="ib-field__hint">{{ 'shops.gstPreparation.settingsCardDescription' | transloco }}</p>
        </div>
        <div class="settings-row-body flex flex-wrap items-center justify-between gap-3">
          @if (details()?.taxProfileActivatedAt; as activatedAt) {
            <p class="ib-field__hint">
              {{ 'shops.taxProfile.activatedOn' | transloco }}
              <strong>{{ activatedAt | date: 'medium' }}</strong>
            </p>
          }
          <a ibButton variant="primary" size="sm" routerLink="/shops/gst-preparation">
            {{ 'shops.gstPreparation.openWorkspace' | transloco }}
          </a>
        </div>
      </section>
    }

    @if (canManage() && status(); as cutover) {
      @if (!cutover.canActivate || cutover.draining) {
        <section class="settings-row-card" role="status">
          <div class="settings-row-meta">
            <h2 class="ib-panel__title">{{ 'shops.offlineCutover.title' | transloco }}</h2>
            <p class="ib-field__hint">{{ 'shops.offlineCutover.description' | transloco }}</p>
          </div>
          <div class="settings-row-body grid gap-3">
            @if (cutover.draining) {
              <p class="tax-profile-notice">{{ 'shops.offlineCutover.drainingNotice' | transloco }}</p>
            } @else {
              <p class="tax-profile-notice">{{ 'shops.offlineCutover.activeLeasesNotice' | transloco }}</p>
            }
            @if (cutover.earliestActivationAt; as earliest) {
              <p class="ib-field__hint">
                {{ 'shops.offlineCutover.earliestActivationLabel' | transloco }}
                <strong>{{ earliest | date: 'medium' }}</strong>
              </p>
            }
            @if (errorKey()) {
              <ib-error-banner [message]="errorKey() | transloco" />
            }
            <div class="flex flex-wrap justify-end gap-2">
              @if (!cutover.draining) {
                <button
                  ibButton
                  variant="primary"
                  size="sm"
                  type="button"
                  [loading]="busy()"
                  [disabled]="busy()"
                  (click)="onStartDrain()"
                >
                  {{ 'shops.offlineCutover.startDrain' | transloco }}
                </button>
              } @else {
                <button
                  ibButton
                  variant="secondary"
                  size="sm"
                  type="button"
                  [loading]="busy()"
                  [disabled]="busy()"
                  (click)="onCancelDrain()"
                >
                  {{ 'shops.offlineCutover.cancelDrain' | transloco }}
                </button>
              }
            </div>
          </div>
        </section>
      }
    }
  `,
})
export class ShopOfflineCutoverPanelComponent {
  private readonly shopService = inject(ShopService);
  private readonly destroyRef = inject(DestroyRef);
  private pending?: Subscription;

  readonly details = input<ShopDetailsDto | null>(null);
  readonly canManage = input(false);

  readonly status = signal<OfflineCutoverStatusDto | null>(null);
  readonly busy = signal(false);
  readonly errorKey = signal('');

  constructor() {
    effect(() => {
      const shopId = this.details()?.shopId ?? '';
      const editable = this.canManage();
      void this.details()?.taxProfileRevision;
      this.pending?.unsubscribe();
      this.errorKey.set('');
      if (!shopId || !editable) {
        this.status.set(null);
        return;
      }
      this.pending = this.shopService
        .getOfflineCutoverStatus(shopId)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: (result) => this.status.set(result),
          error: () => this.status.set(null),
        });
    });
  }

  onStartDrain(): void {
    const shopId = this.details()?.shopId;
    if (!shopId || this.busy()) return;
    this.busy.set(true);
    this.errorKey.set('');
    this.shopService
      .startOfflineCutoverDrain(shopId)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (result) => this.status.set(result),
        error: () => this.errorKey.set('errors.shops.offlineCutoverActionFailed'),
      });
  }

  onCancelDrain(): void {
    const shopId = this.details()?.shopId;
    if (!shopId || this.busy()) return;
    this.busy.set(true);
    this.errorKey.set('');
    this.shopService
      .cancelOfflineCutoverDrain(shopId)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (result) => this.status.set(result),
        error: () => this.errorKey.set('errors.shops.offlineCutoverActionFailed'),
      });
  }
}
