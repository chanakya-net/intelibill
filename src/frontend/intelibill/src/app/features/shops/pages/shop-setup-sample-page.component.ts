import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { IbButtonDirective, IbErrorBannerComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideArrowLeft, LucideCheck, LucidePrinter, LucideRefreshCw } from '@lucide/angular';
import { finalize, type Subscription } from 'rxjs';

import { injectScopedPrint } from '../../../core/context/scoped-print';
import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import { SaleInvoiceA4Component } from '../../sales/components/sale-invoice-a4.component';
import { SaleInvoiceThermalComponent } from '../../sales/components/sale-invoice-thermal.component';
import { SHOP_SECURITY_SUSPENDED_KEY, isSecuritySuspension, setupLicenceError } from '../services/shop-setup-access';
import { setupReasonKey } from '../services/shop-setup-reason';
import { ShopSetupSecurityEvents } from '../services/shop-setup-security-events';
import type { ShopSetupPreferences, ShopSetupSample } from '../services/shop-setup.models';
import { ShopSetupService } from '../services/shop-setup.service';
import { PageSkeletonComponent } from '../../../shared/components/page-skeleton/page-skeleton.component';
import { UiKitStylesComponent } from '../../../shared/styles/ui-kit/ui-kit-styles.component';

@Component({
  selector: 'app-shop-setup-sample-page',
  standalone: true,
  imports: [
    IbButtonDirective,
    IbErrorBannerComponent,
    LucideArrowLeft,
    LucideCheck,
    LucidePrinter,
    LucideRefreshCw,
    PageSkeletonComponent,
    RouterLink,
    SaleInvoiceA4Component,
    SaleInvoiceThermalComponent,
    TranslocoPipe,
    UiKitStylesComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './shop-setup-sample-page.component.html',
  styleUrl: './shop-setup-sample-page.component.scss',
})
export class ShopSetupSamplePageComponent {
  private readonly printCurrent = injectScopedPrint();
  private readonly service = inject(ShopSetupService);
  private readonly context = inject(ShopContextService);
  private readonly destroyRef = inject(DestroyRef);
  private reads: Subscription[] = [];
  private acknowledgement?: Subscription;
  private readGeneration = 0;

  readonly sample = signal<ShopSetupSample | null>(null);
  readonly format = signal<'a4' | 'thermal'>('a4');
  readonly preferences = signal<ShopSetupPreferences | null>(null);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly failureKey = signal<string | null>(null);
  readonly failureReasons = signal<readonly string[]>([]);
  readonly saveError = signal<string | null>(null);

  constructor() {
    this.destroyRef.onDestroy(
      this.context.onDetach(() => {
        this.cancelReads();
        this.sample.set(null);
        this.preferences.set(null);
        this.failureKey.set(null);
        this.failureReasons.set([]);
        this.saveError.set(null);
      }),
    );
    inject(ShopSetupSecurityEvents)
      .forMountedShop()
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.withdraw());
    this.refresh();
  }

  refresh(): void {
    this.cancelReads();
    this.failureKey.set(null);
    this.failureReasons.set([]);
    this.sample.set(null);
    this.preferences.set(null);
    const scope = this.context.scope();
    if (!scope?.shopId) {
      this.failureKey.set('shopSetup.loadFailed');
      return;
    }

    this.loading.set(true);
    const generation = this.readGeneration;
    const read = this.service
      .getSample(scope)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
        next: (sample) => {
          if (!this.isCurrent(scope)) {
            return;
          }
          if (sample.isSample === true && sample.document?.version === 3 && sample.document.number === '') {
            this.sample.set(sample);
          } else {
            this.failureKey.set('shopSetup.loadFailed');
          }
        },
        error: (error: { status?: number; error?: { errors?: Array<{ code: string }> } }) => {
          if (!this.isCurrent(scope)) {
            return;
          }
          if (this.withdrawIfSuspended(error.error)) {
            return;
          }
          this.failureKey.set(error.status === 409 ? 'shopSetup.sampleUnavailable' : 'shopSetup.loadFailed');
          if (error.status === 409) {
            this.failureReasons.set(
              (error.error?.errors ?? [])
                .filter(({ code }) => code !== 'ShopSetup.SampleUnavailable')
                .map(({ code }) => setupReasonKey(code)),
            );
          }
        },
      });
    this.reads.push(read);
    if (generation === this.readGeneration) {
      this.loadPreferences(scope);
    }
  }

  acknowledge(): void {
    const scope = this.context.scope();
    const preferences = this.preferences();
    if (!scope?.shopId || !preferences || preferences.canSavePreferences === false || !this.sample() || this.saving()) {
      return;
    }

    this.saving.set(true);
    this.saveError.set(null);
    this.acknowledgement = this.service
      .save(scope, {
        expectedVersion: preferences.version,
        showOnStartup: preferences.showOnStartup,
        acknowledgeSample: true,
      })
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: (saved) => {
          if (this.isCurrent(scope)) {
            this.preferences.set(saved);
          }
        },
        error: (error: { status?: number; error?: unknown }) => {
          if (!this.isCurrent(scope) || this.withdrawIfSuspended(error.error)) {
            return;
          }
          this.saveError.set(
            setupLicenceError(error.error) ?? (error.status === 409 ? 'shopSetup.conflict' : 'shopSetup.saveFailed'),
          );
          this.loadPreferences(scope);
        },
      });
  }

  print(): void {
    if (this.sample()) {
      this.printCurrent();
    }
  }

  private loadPreferences(scope: ShopScope): void {
    const read = this.service
      .getPreferences(scope)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (preferences) => {
          if (this.isCurrent(scope)) {
            this.preferences.set(preferences);
          }
        },
        error: (error: { error?: unknown }) => {
          if (this.isCurrent(scope) && !this.withdrawIfSuspended(error.error)) {
            this.preferences.set(null);
          }
        },
      });
    this.reads.push(read);
  }

  /** A security suspension withdraws the shop's data, so nothing already on the page may stay or arrive. */
  private withdrawIfSuspended(error: unknown): boolean {
    if (!isSecuritySuspension(error)) {
      return false;
    }
    this.withdraw();
    return true;
  }

  private withdraw(): void {
    this.cancelReads();
    this.acknowledgement?.unsubscribe();
    this.loading.set(false);
    this.sample.set(null);
    this.preferences.set(null);
    this.saveError.set(null);
    this.failureReasons.set([]);
    this.failureKey.set(SHOP_SECURITY_SUSPENDED_KEY);
  }

  private cancelReads(): void {
    this.readGeneration++;
    this.reads.forEach((read) => read.unsubscribe());
    this.reads = [];
  }

  private isCurrent(scope: ShopScope): boolean {
    return this.context.isCurrent(scope) && this.context.epoch() === scope.epoch;
  }
}
