import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import {
  IbButtonDirective,
  IbCardComponent,
  IbErrorBannerComponent,
  IbKbdComponent,
  IbPageHeaderComponent,
  IbShortcutRegistryService,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { LucideArrowRight, LucideCheck, LucideRefreshCw } from '@lucide/angular';
import { finalize, type Subscription } from 'rxjs';

import { AuthService } from '../../../core/auth/auth.service';
import { ShopContextService } from '../../../core/context/shop-context.service';
import type { ShopScope } from '../../../core/context/shop-scope';
import { ManageShopOverlayComponent } from '../components/manage-shop-overlay.component';
import {
  SHOP_SECURITY_SUSPENDED_KEY,
  isSecuritySuspension,
  setupLicenceError,
  shopSetupAccessFor,
  shopSetupStatusKey,
} from '../services/shop-setup-access';
import { setupReasonKey } from '../services/shop-setup-reason';
import { ShopSetupSecurityEvents } from '../services/shop-setup-security-events';
import type { ShopSetupStatus } from '../services/shop-setup.models';
import { ShopSetupService } from '../services/shop-setup.service';

@Component({
  selector: 'app-shop-setup-page',
  standalone: true,
  imports: [
    IbButtonDirective,
    IbCardComponent,
    IbErrorBannerComponent,
    IbKbdComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideArrowRight,
    LucideCheck,
    LucideRefreshCw,
    ManageShopOverlayComponent,
    RouterLink,
    TranslocoPipe,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './shop-setup-page.component.html',
  styleUrl: './shop-setup-page.component.scss',
})
export class ShopSetupPageComponent {
  private readonly service = inject(ShopSetupService);
  private readonly context = inject(ShopContextService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly transloco = inject(TranslocoService);
  private readonly activeLang = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });
  private read?: Subscription;
  private preferenceSave?: Subscription;
  private cleanupShortcuts?: () => void;

  readonly status = signal<ShopSetupStatus | null>(null);
  readonly loading = signal(false);
  readonly loadFailed = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly saving = signal(false);
  readonly saveError = signal<string | null>(null);
  readonly settingsStep = signal<1 | 2 | null>(null);
  readonly activeShops = computed(
    () => this.auth.session()?.shops.filter((shop) => shop.shopId === this.context.scope()?.shopId) ?? [],
  );
  readonly reasonKey = setupReasonKey;
  readonly setupAccess = computed(() => shopSetupAccessFor(this.context.scope()?.shopId ?? null, this.status()?.setupAccess));
  readonly licenceStatusKey = computed(() => shopSetupStatusKey(this.setupAccess()));
  readonly canStartSale = computed(() => this.status()?.canTrade === true && this.setupAccess()?.hasOperatingAccess === true);

  constructor() {
    this.destroyRef.onDestroy(
      this.context.onDetach(() => {
        this.read?.unsubscribe();
        this.status.set(null);
        this.settingsStep.set(null);
        this.loadFailed.set(false);
        this.saveError.set(null);
      }),
    );
    inject(ShopSetupSecurityEvents)
      .forMountedShop()
      .pipe(takeUntilDestroyed())
      .subscribe(() => {
        this.read?.unsubscribe();
        this.preferenceSave?.unsubscribe();
        this.status.set(null);
        this.settingsStep.set(null);
        this.saveError.set(null);
        this.loadError.set(SHOP_SECURITY_SUSPENDED_KEY);
        this.loadFailed.set(true);
      });
    effect(() => {
      this.activeLang();
      this.cleanupShortcuts?.();
      this.cleanupShortcuts = this.shortcuts.registerMany([
        {
          id: 'shop-setup-refresh',
          keys: 'r',
          displayKeys: ['R'],
          label: this.transloco.translate('shopSetup.refresh'),
          group: this.transloco.translate('shell.shortcutGroups.screen'),
          enabled: () => !this.loading() && !this.saving() && !this.settingsStep(),
          run: () => this.refresh(),
        },
      ]);
    });
    this.destroyRef.onDestroy(() => this.cleanupShortcuts?.());
    this.refresh();
  }

  stepTone(state: string): IbTagTone {
    if (state === 'complete') {
      return 'success';
    }
    if (state === 'incomplete') {
      return 'warn';
    }
    return 'neutral';
  }

  refresh(): void {
    const scope = this.context.scope();
    this.read?.unsubscribe();
    this.loadFailed.set(false);
    this.loadError.set(null);
    if (!scope?.shopId) {
      this.loadFailed.set(true);
      return;
    }

    this.loading.set(true);
    this.read = this.service
      .getStatus(scope)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
        next: (status) => {
          if (!this.isCurrent(scope)) {
            return;
          }
          if (status.shopId === scope.shopId && status.contractVersion === 1) {
            this.status.set(status);
          } else {
            this.status.set(null);
            this.loadFailed.set(true);
          }
        },
        error: (error: { error?: unknown }) => {
          if (!this.isCurrent(scope)) {
            return;
          }
          this.status.set(null);
          this.loadError.set(setupLicenceError(error.error) ?? null);
          this.loadFailed.set(true);
        },
      });
  }

  closeSettings(): void {
    this.settingsStep.set(null);
    this.refresh();
  }

  leave(path: '/dashboard' | '/sales/new'): void {
    if (this.saving() || (path === '/sales/new' && !this.canStartSale())) {
      return;
    }
    const status = this.status();
    const scope = this.context.scope();
    if (
      !status ||
      !scope?.shopId ||
      status.shopId !== scope.shopId ||
      !status.permissions.canSavePreferences ||
      !status.preferences.showOnStartup
    ) {
      void this.router.navigateByUrl(path);
      return;
    }

    this.saving.set(true);
    this.saveError.set(null);
    this.preferenceSave = this.service
      .save(scope, {
        expectedVersion: status.preferences.version,
        showOnStartup: false,
        acknowledgeSample: false,
      })
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: () => {
          if (this.isCurrent(scope)) {
            void this.router.navigateByUrl(path);
          }
        },
        error: (error: { status?: number; error?: unknown }) => {
          if (!this.isCurrent(scope)) {
            return;
          }
          this.saveError.set(
            setupLicenceError(error.error) ?? (error.status === 409 ? 'shopSetup.conflict' : 'shopSetup.saveFailed'),
          );
          // A security suspension withdraws the checklist at once. Only the fresh read below can bring it back.
          if (isSecuritySuspension(error.error)) {
            this.status.set(null);
            this.settingsStep.set(null);
          }
          this.refresh();
        },
      });
  }

  private isCurrent(scope: ShopScope): boolean {
    return this.context.isCurrent(scope) && this.context.epoch() === scope.epoch;
  }
}
