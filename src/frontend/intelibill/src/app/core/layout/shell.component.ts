import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, PRIMARY_OUTLET, Router, RouterLink, RouterOutlet } from '@angular/router';
import {
  IbCommandPaletteComponent,
  IbConfirmHostComponent,
  IbKbdComponent,
  IbShortcutRegistryService,
  IbShortcutsDialogComponent,
  IbThemeToggleComponent,
  IbToastHostComponent,
} from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  LucideAlertTriangle,
  LucideChevronDown,
  LucideKeyboard,
  LucidePanelLeftClose,
  LucidePanelLeftOpen,
  LucidePlus,
  LucideRefreshCw,
  LucideSearch,
  LucideStore,
} from '@lucide/angular';
import { Store } from '@ngrx/store';
import { BrnPopover, BrnPopoverContent, BrnPopoverTrigger } from '@spartan-ng/brain/popover';
import { filter, map } from 'rxjs';

import { LicenseNoticeComponent } from '../../features/billing/status/license-notice.component';
import { ShopSubscriptionRibbonComponent } from '../../features/billing/status/shop-subscription-ribbon.component';
import { OfflineSalesDeviceEnablementService } from '../../features/sales/services/offline-sales-device-enablement.service';
import { CreateShopOverlayComponent } from '../../features/shops/components/create-shop-overlay.component';
import {
  offlineEnablementErrorKeyForReason,
  offlineEnablementProgressKey,
} from '../../features/shops/components/manage-shop/manage-shop-offline.helper';
import { ShopOverlayTriggersService } from '../../features/shops/services/shop-overlay-triggers.service';
import { ShopsActions } from '../../features/shops/state/shops.actions';
import { selectShopDetailsEntities, selectShops, selectShopsSubmitting } from '../../features/shops/state/shops.selectors';
import { ChangePasswordOverlayComponent } from '../../features/users/components/change-password-overlay.component';
import { UsersActions } from '../../features/users/state/users.actions';
import { GstReturnsCapabilityNoticeComponent } from '../../shared/gst/gst-returns-capability-notice.component';
import { UiKitStylesComponent } from '../../shared/styles/ui-kit/ui-kit-styles.component';
import { AuthService } from '../auth/auth.service';
import { ShopContextService } from '../context/shop-context.service';
import { DEFAULT_LANGUAGE, type SupportedLanguage } from '../i18n/language.constants';
import { LocalizationService } from '../i18n/localization.service';
import { OfflinePackService } from '../service-worker/offline-pack.service';
import { OfflinePackUpdateService } from '../service-worker/offline-pack-update.service';
import { ProtectedCacheSafetyService } from '../service-worker/protected-cache-safety.service';
import { NetworkStatusService } from '../services/network-status.service';
import { AppShellActions } from '../state/app-shell.actions';
import { selectSidebarCollapsed, selectSidebarPinned } from '../state/app-shell.selectors';
import type { RootState } from '../state/app.state';
import { type OfflineSalesDeviceSettings, OfflineSalesDeviceSettingsStorage } from '../storage/offline-sales-device-settings.storage';
import { MobileNavComponent } from './mobile-nav.component';
import { NotificationBellComponent } from './notifications/notification-bell.component';
import { ShellGlobalStylesComponent } from './shell-global-styles.component';
import { ShellMenuService } from './shell-menu.service';
import { ShellShortcutsService } from './shell-shortcuts.service';
import { ShopPermissionsService } from './shop-permissions.service';
import { SidebarNavComponent } from './sidebar-nav.component';
import { SidebarProfileMenuComponent } from './sidebar-profile-menu.component';

@Component({
  selector: 'app-shell',
  standalone: true,
  providers: [ShellShortcutsService],
  imports: [
    BrnPopover,
    BrnPopoverContent,
    BrnPopoverTrigger,
    RouterLink,
    RouterOutlet,
    CreateShopOverlayComponent,
    ChangePasswordOverlayComponent,
    MobileNavComponent,
    NotificationBellComponent,
    SidebarNavComponent,
    SidebarProfileMenuComponent,
    TranslocoPipe,
    UiKitStylesComponent,
    GstReturnsCapabilityNoticeComponent,
    ShellGlobalStylesComponent,
    LicenseNoticeComponent,
    ShopSubscriptionRibbonComponent,
    IbCommandPaletteComponent,
    IbConfirmHostComponent,
    IbKbdComponent,
    IbShortcutsDialogComponent,
    IbThemeToggleComponent,
    IbToastHostComponent,
    LucideAlertTriangle,
    LucideChevronDown,
    LucideKeyboard,
    LucidePanelLeftClose,
    LucidePanelLeftOpen,
    LucidePlus,
    LucideRefreshCw,
    LucideSearch,
    LucideStore,
  ],
  templateUrl: './shell.component.html',
  styleUrls: ['./shell.component.scss', './shell.responsive.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ShellComponent {
  private readonly authService = inject(AuthService);
  private readonly store = inject(Store<RootState>);
  private readonly router = inject(Router);
  private readonly localizationService = inject(LocalizationService);
  private readonly shopPermissionsService = inject(ShopPermissionsService);
  private readonly networkStatus = inject(NetworkStatusService);
  private readonly offlineDeviceSettingsStorage = inject(OfflineSalesDeviceSettingsStorage);
  private readonly offlineDeviceEnablement = inject(OfflineSalesDeviceEnablementService);
  private readonly offlinePack = inject(OfflinePackService);
  private readonly appUpdate = inject(OfflinePackUpdateService);
  private readonly shopContext = inject(ShopContextService);
  private readonly cacheSafety = inject(ProtectedCacheSafetyService);
  private readonly shellShortcuts = inject(ShellShortcutsService);

  readonly shortcutsRegistry = inject(IbShortcutRegistryService);
  readonly menuService = inject(ShellMenuService);
  readonly cmdkKeys = this.shortcutsRegistry.formatCombo('Mod+K');

  readonly isScopeTransitioning = this.shopContext.transitioning;
  readonly isShopDataRestricted = this.shopContext.dataRestricted;
  readonly hideShopData = computed(() => this.isShopDataRestricted() && !this.isShopIndependentRoute());

  readonly cacheSafetyNoticeKey = computed(() => {
    switch (this.cacheSafety.state()) {
      case 'reloadRequired':
        return 'shell.cacheSafety.reloadRequired';
      case 'blocked':
        return 'shell.cacheSafety.blocked';
      default:
        return null;
    }
  });

  readonly isAppUpdateReady = computed(() => this.appUpdate.updateReady() || this.offlinePack.reloadRequired());
  readonly isAppUpdateApplying = this.appUpdate.applying;
  readonly appUpdateErrorKey = this.appUpdate.applyErrorKey;
  readonly appUpdateMessageKey = computed(
    () =>
      this.appUpdate.applyErrorKey() ??
      (this.offlinePack.reloadRequired() ? 'shell.appUpdate.offlineNeedsUpdate' : 'shell.appUpdate.ready'),
  );
  readonly isAppVersionUnrecoverable = this.appUpdate.unrecoverable;

  private readonly routedUrl = toSignal(
    this.router.events.pipe(
      filter((event): event is NavigationEnd => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
    ),
    { initialValue: this.router.getCurrentNavigation()?.finalUrl?.toString() ?? this.router.url },
  );

  private readonly isShopIndependentRoute = computed(() => {
    const primary = this.router.parseUrl(this.routedUrl()).root.children[PRIMARY_OUTLET];
    const segments = primary?.segments.map((segment) => segment.path);
    return segments?.[0] === 'billing' || segments?.join('/') === 'account/security';
  });

  readonly isBillingRoute = computed(() => {
    const primary = this.router.parseUrl(this.routedUrl()).root.children[PRIMARY_OUTLET];
    return primary?.segments[0]?.path === 'billing';
  });

  readonly isSigningOut = signal(false);
  readonly isShopMenuOpen = signal(false);
  readonly offlineDeviceSettings = signal<OfflineSalesDeviceSettings | null>(null);
  readonly isOfflineSalesEnablePending = signal(false);
  readonly offlineSalesToggleErrorKey = signal('');
  private readonly shopOverlayTriggers = inject(ShopOverlayTriggersService);
  readonly showCreateShopOverlayManual = signal(false);
  readonly showCreateShopOverlayAuto = signal(false);
  readonly showChangePasswordOverlay = signal(false);
  readonly currentLanguage = this.localizationService.currentLanguage;

  readonly session = this.authService.session;
  private readonly storedShops = this.store.selectSignal(selectShops);
  readonly shops = computed(() => (this.storedShops().length > 0 ? this.storedShops() : this.session()?.shops ?? []));
  readonly shopDetailsById = this.store.selectSignal(selectShopDetailsEntities);
  readonly isShopsSubmitting = this.store.selectSignal(selectShopsSubmitting);
  readonly activeShop = this.shopPermissionsService.activeShop;
  readonly activeShopId = this.shopPermissionsService.activeShopId;
  readonly canManageOfflineSales = computed(() => this.shopPermissionsService.isOwnerOrManagerOfActiveShop());
  readonly isOfflineSalesEnabled = computed(() => !!this.offlineDeviceSettings()?.enabled);
  readonly isOfflinePackIncomplete = computed(
    () => this.isOfflineSalesEnabled() && this.offlinePack.status()?.state === 'incomplete',
  );
  readonly offlineSalesProgressKey = computed(() => offlineEnablementProgressKey(this.offlineDeviceEnablement.step()));
  readonly offlineSalesToggleLabelKey = computed(() => {
    if (this.isOfflineSalesEnablePending()) {
      return this.offlineSalesProgressKey();
    }
    if (this.isOfflinePackIncomplete()) {
      return 'shell.offlineSalesPackIncomplete';
    }
    return this.isOfflineSalesEnabled() ? 'shell.offlineSalesEnabled' : 'shell.offlineSalesDisabled';
  });

  readonly offlineStatusShortKey = computed(() => {
    if (this.isOfflineSalesEnablePending()) {
      return 'shell.offlineEnabling';
    }
    if (this.isOfflinePackIncomplete()) {
      return 'shell.offlineIncomplete';
    }
    return this.isOfflineSalesEnabled() ? 'shell.offlineReady' : 'shell.onlineSynced';
  });

  readonly activeShopLabel = computed(() => {
    const activeShop = this.activeShop();
    if (!activeShop) {
      return null;
    }
    const pincode = this.isShopDataRestricted() ? null : this.shopDetailsById()[activeShop.shopId]?.pincode?.trim();
    return pincode ? `${activeShop.shopName} - ${pincode}` : activeShop.shopName;
  });

  readonly profileActions = computed(() => this.menuService.profileActions(this.buildProfileCallbacks()));
  readonly profileMenuItems = computed(() => this.menuService.profileMenuItems(this.buildProfileCallbacks()));

  readonly sidebarCollapsed = this.store.selectSignal(selectSidebarCollapsed);
  readonly sidebarPinned = this.store.selectSignal(selectSidebarPinned);

  readonly profileInitials = computed(() => {
    const user = this.session()?.user;
    if (!user) {
      return 'U';
    }
    const first = user.firstName?.trim().charAt(0).toUpperCase() ?? '';
    const last = user.lastName?.trim().charAt(0).toUpperCase() ?? '';
    return `${first}${last}`.trim() || user.email?.trim().charAt(0).toUpperCase() || 'U';
  });

  readonly profileDisplayName = computed(() => {
    const user = this.session()?.user;
    if (!user) {
      return this.localizationService.translate('shell.userFallback');
    }
    return user.firstName?.trim() || user.email || this.localizationService.translate('shell.userFallback');
  });

  constructor() {
    this.shellShortcuts.start();

    effect(() => {
      if (this.isShopIndependentRoute()) {
        this.showCreateShopOverlayAuto.set(false);
      } else if (this.authService.needsShopSetup()) {
        this.showCreateShopOverlayAuto.set(true);
      }
    });

    effect(() => {
      if (this.session() === null) {
        untracked(() => void this.router.navigateByUrl('/login'));
      }
    });

    effect(() => {
      const shopId = this.activeShopId();
      this.offlineDeviceSettings.set(shopId ? this.offlineDeviceSettingsStorage.loadSettings(shopId) : null);
      this.offlineSalesToggleErrorKey.set('');
    });

    this.store.dispatch(ShopsActions.loadShopsRequested());
    effect(() => {
      if (this.shopOverlayTriggers.openCreateShopTick() > 0) {
        untracked(() => this.showCreateShopOverlayManual.set(true));
      }
    });
  }

  onSignOut(): void {
    if (this.isSigningOut()) {
      return;
    }
    this.isSigningOut.set(true);
    this.authService.signOutAndRedirect().subscribe({
      complete: () => {
        this.isSigningOut.set(false);
      },
    });
  }

  async onToggleOfflineSales(): Promise<void> {
    if (this.isOfflineSalesEnablePending()) {
      return;
    }
    const shopId = this.activeShopId();
    if (!shopId || !this.canManageOfflineSales()) {
      return;
    }
    if (this.isOfflineSalesEnabled()) {
      const next = this.offlineDeviceSettingsStorage.updateSettings(shopId, (current) => ({
        ...current,
        enabled: false,
      }));
      this.offlineDeviceSettings.set(next);
      this.offlineSalesToggleErrorKey.set('');
      void this.offlinePack.release();
      return;
    }

    await this.networkStatus.checkConnectivity();
    if (!this.networkStatus.canReachApi()) {
      this.offlineSalesToggleErrorKey.set('offlineSalesDevice.errors.apiUnreachable');
      return;
    }

    this.isOfflineSalesEnablePending.set(true);
    this.offlineSalesToggleErrorKey.set('');
    try {
      const label = this.offlineDeviceSettings()?.label?.trim() ?? '';
      const result = await this.offlineDeviceEnablement.enableForShop(shopId, label);
      if (!result.ok) {
        this.offlineSalesToggleErrorKey.set(
          offlineEnablementErrorKeyForReason(result.reason, result.errorCode, result.packFailure),
        );
        return;
      }
      this.offlineDeviceSettings.set(result.settings);
    } finally {
      this.isOfflineSalesEnablePending.set(false);
    }
  }

  onToggleShopMenu(): void {
    if (this.shops().length === 0) {
      return;
    }
    this.isShopMenuOpen.update((open) => !open);
  }

  onShopMenuStateChanged(state: 'open' | 'closed'): void {
    const open = state === 'open';
    if (this.isShopMenuOpen() !== open) {
      this.isShopMenuOpen.set(open);
      if (open) this.store.dispatch(ShopsActions.loadShopsRequested());
    }
  }

  onShopMenuClosed(): void {
    if (this.isShopMenuOpen()) {
      this.isShopMenuOpen.set(false);
    }
  }

  onSelectShop(shopId: string): void {
    if (this.isShopsSubmitting()) {
      return;
    }
    if (shopId === this.activeShopId()) {
      this.isShopMenuOpen.set(false);
      return;
    }
    this.store.dispatch(ShopsActions.clearError());
    this.store.dispatch(ShopsActions.clearMutationStatus());
    this.store.dispatch(ShopsActions.switchActiveShopRequested({ shopId }));
    this.isShopMenuOpen.set(false);
  }

  onCloseMenus(): void {
    this.isShopMenuOpen.set(false);
  }

  onReloadForCacheSafety(): void {
    this.cacheSafety.reload();
  }

  onApplyAppUpdate(): void {
    void this.appUpdate.applyUpdate();
  }

  onReloadUnrecoverableVersion(): void {
    this.appUpdate.reload();
  }

  onToggleSidebar(): void {
    this.store.dispatch(AppShellActions.toggleSidebar());
  }

  onExpandSidebar(): void {
    if (this.sidebarCollapsed()) {
      this.store.dispatch(AppShellActions.setSidebarCollapsed({ collapsed: false }));
    }
  }

  onToggleSidebarPin(): void {
    this.store.dispatch(AppShellActions.toggleSidebarPinned());
  }

  onAutoHideSidebar(): void {
    if (this.sidebarPinned() || this.sidebarCollapsed()) {
      return;
    }
    this.store.dispatch(AppShellActions.setSidebarCollapsed({ collapsed: true }));
  }

  onOpenChangePassword(): void {
    this.showChangePasswordOverlay.set(true);
  }

  onOpenAddShop(): void {
    this.showCreateShopOverlayManual.set(true);
  }

  onOpenManageShop(): void {
    this.onCloseMenus();
    void this.router.navigateByUrl('/shops/settings');
  }

  onOpenShopSetup(): void {
    this.onCloseMenus();
    void this.router.navigateByUrl('/shops/setup');
  }

  onProfileOverlayClose(): void {
    this.showChangePasswordOverlay.set(false);
  }

  onOpenAccountSecurity(): void {
    if (this.isShopsSubmitting()) {
      return;
    }
    this.showCreateShopOverlayManual.set(false);
    void this.router.navigateByUrl('/account/security');
  }

  onOpenBilling(): void {
    if (this.isShopsSubmitting()) {
      return;
    }
    this.showCreateShopOverlayManual.set(false);
    void this.router.navigateByUrl('/billing');
  }

  onCreateShopOverlayClose(): void {
    this.showCreateShopOverlayAuto.set(false);
    this.showCreateShopOverlayManual.set(false);
    if (!this.authService.needsShopSetup()) {
      return;
    }
    this.onSignOut();
  }

  onLanguageSelected(language: SupportedLanguage): void {
    if (this.currentLanguage() === language) {
      return;
    }
    void this.localizationService.setLanguage(language);
    const user = this.session()?.user;
    if (!user) {
      return;
    }
    this.store.dispatch(UsersActions.clearError());
    this.store.dispatch(
      UsersActions.updateProfileRequested({
        payload: {
          email: user.email ?? '',
          phoneNumber: user.phoneNumber,
          firstName: user.firstName,
          lastName: user.lastName,
          language: language || user.language || DEFAULT_LANGUAGE,
        },
      }),
    );
  }

  private buildProfileCallbacks() {
    return {
      onLanguageSelected: (language: SupportedLanguage) => this.onLanguageSelected(language),
      closeMenus: () => this.onCloseMenus(),
      isSigningOut: this.isSigningOut(),
      navigate: (path: string) => {
        this.onCloseMenus();
        void this.router.navigate([path]);
      },
      onSignOut: () => this.onSignOut(),
      hasShops: this.shops().length > 0,
      onOpenAddShop: () => this.onOpenAddShop(),
      onOpenManageShop: () => this.onOpenManageShop(),
      onOpenChangePassword: () => this.onOpenChangePassword(),
    };
  }
}
