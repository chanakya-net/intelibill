/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { NavigationEnd, Router } from '@angular/router';
import { RouterTestingHarness, RouterTestingModule } from '@angular/router/testing';
import { Store } from '@ngrx/store';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { EMPTY, of, filter, firstValueFrom } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';

import type { AuthSession, UserShop } from '../auth/auth.models';
import { AuthService } from '../auth/auth.service';
import type { ShopDetails } from '../../features/shops/services/shop.service';
import { ShopsActions } from '../../features/shops/state/shops.actions';
import {
  selectShopDetailsEntities,
  selectShops,
  selectShopsSubmitting,
} from '../../features/shops/state/shops.selectors';
import { UsersActions } from '../../features/users/state/users.actions';
import { LocalizationService } from '../i18n/localization.service';
import type { SupportedLanguage } from '../i18n/language.constants';
import { DEFAULT_LANGUAGE } from '../i18n/language.constants';
import { ShellComponent } from './shell.component';
import { ShopContextService } from '../context/shop-context.service';
import { AppReloadService } from '../services/app-reload.service';
import type { CacheSafetyState } from '../service-worker/protected-cache-migration.service';
import { OfflinePackService } from '../service-worker/offline-pack.service';
import { OfflinePackUpdateService } from '../service-worker/offline-pack-update.service';
import type { OfflinePackStatus } from '../storage/offline-pack-status.storage';
import { ProtectedCacheSafetyService } from '../service-worker/protected-cache-safety.service';
import { selectSidebarCollapsed, selectSidebarPinned } from '../state/app-shell.selectors';
import { LicenseNoticeService } from '../../features/billing/status/license-notice.service';
import { SubscriptionStatusService } from '../../features/billing/status/subscription-status.service';
import { ExportJobsService } from '../notifications/export-jobs.service';
import { ShopUpdatesSignalRService } from '../services/shop-updates-signalr.service';

@Component({ standalone: true, template: '<p>Account content</p>' })
class AccountRouteStub {}

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('ShellComponent', () => {
  const sessionSignal = signal<AuthSession>({
    accessToken: 'access-token',
    refreshToken: 'refresh-token',
    accessTokenExpiresAt: new Date(Date.now() + 60_000).toISOString(),
    refreshTokenExpiresAt: new Date(Date.now() + 120_000).toISOString(),
    rememberMe: true,
    user: {
      id: 'user-1',
      email: 'test@example.com',
      phoneNumber: null,
      firstName: 'Test',
      lastName: 'User',
      language: 'en-IN',
    },
    activeShopId: 'shop-1',
    shops: [
      { shopId: 'shop-1', shopName: 'Main', role: 'Owner', isDefault: true, lastUsedAt: null },
    ],
  });

  const authService = {
    needsShopSetup: signal(false),
    session: sessionSignal,
    signOutAndRedirect: vi.fn<AuthService['signOutAndRedirect']>(),
  };

  const shopsSignal = signal<readonly UserShop[]>([
    { shopId: 'shop-1', shopName: 'Main', role: 'Owner', isDefault: true, lastUsedAt: null },
  ]);

  const shopDetailsByIdSignal = signal<Record<string, ShopDetails>>({
    'shop-1': {
      shopId: 'shop-1',
      name: 'Main',
      address: 'Address',
      city: 'City',
      state: 'State',
      pincode: '560001',
      contactPerson: null,
      mobileNumber: null,
      gstNumber: null,
      bankName: null,
      bankAccountNumber: null,
      bankAccountType: null,
      ifscCode: null,
      accountHolderName: null,
    },
  });

  const shopsSubmittingSignal = signal(false);
  const sidebarCollapsedSignal = signal(false);
  const sidebarPinnedSignal = signal(false);
  const currentLanguage = signal(DEFAULT_LANGUAGE);

  const localizationService = {
    currentLanguage,
    translate: (value: string) => value,
    setLanguage: vi.fn((language: SupportedLanguage) => {
      currentLanguage.set(language);
      return Promise.resolve();
    }),
  };

  const store = {
    dispatch: vi.fn(),
    selectSignal: vi.fn((selector: unknown) => {
      if (selector === selectShops) {
        return shopsSignal;
      }

      if (selector === selectShopDetailsEntities) {
        return shopDetailsByIdSignal;
      }

      if (selector === selectShopsSubmitting) {
        return shopsSubmittingSignal;
      }

      if (selector === selectSidebarCollapsed) {
        return sidebarCollapsedSignal;
      }

      if (selector === selectSidebarPinned) {
        return sidebarPinnedSignal;
      }

      return signal(false);
    }),
  };

  function configureTestBed() {
    TestBed.configureTestingModule({
      imports: [
        ShellComponent,
        RouterTestingModule.withRoutes([]),
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        { provide: AuthService, useValue: authService },
        { provide: Store, useValue: store },
        { provide: LocalizationService, useValue: localizationService },
        { provide: AppReloadService, useValue: { restartAtAppRoot: vi.fn() } },
        { provide: LicenseNoticeService, useValue: { shop: () => EMPTY, account: () => EMPTY } },
        { provide: SubscriptionStatusService, useValue: { shop: () => EMPTY, tradingAuthority: () => EMPTY, account: () => EMPTY } },
        {
          provide: ShopUpdatesSignalRService,
          useValue: { authorityChanged$: EMPTY, exportJobCompleted$: EMPTY, reconnected$: EMPTY },
        },
        { provide: ExportJobsService, useValue: { list: () => EMPTY } },
      ],
    });
  }

  function createFixture() {
    configureTestBed();
    const fixture = TestBed.createComponent(ShellComponent);
    fixture.detectChanges();
    return fixture;
  }

  function setup(): ShellComponent {
    return createFixture().componentInstance;
  }

  beforeEach(() => {
    const currentSession = sessionSignal();
    sessionSignal.set({
      ...currentSession,
      activeShopId: 'shop-1',
      shops: [
        {
          shopId: 'shop-1',
          shopName: 'Main',
          role: 'Owner',
          isDefault: true,
          lastUsedAt: null,
        },
        {
          shopId: 'shop-2',
          shopName: 'Secondary',
          role: 'Owner',
          isDefault: false,
          lastUsedAt: null,
        },
      ],
    });
    shopsSignal.set(sessionSignal().shops);
    currentLanguage.set(DEFAULT_LANGUAGE);
    authService.signOutAndRedirect.mockReset();
    authService.signOutAndRedirect.mockReturnValue(of(void 0));
    store.dispatch.mockReset();
    authService.needsShopSetup.set(false);
    store.selectSignal.mockClear();
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('renders the shared style hosts first, so their rules are in place before the shell paints', () => {
    const fixture = createFixture();
    const hosts = Array.from(fixture.nativeElement.children as HTMLCollection).map((element) =>
      element.tagName.toLowerCase(),
    );

    expect(hosts.slice(0, 2)).toEqual(['app-ui-kit-styles', 'app-shell-global-styles']);
  });

  it('opens add shop overlay and closes it after dismissal', () => {
    const component = setup();

    component.onOpenAddShop();
    expect(component.showCreateShopOverlayAuto() || component.showCreateShopOverlayManual()).toBe(
      true,
    );

    component.onCreateShopOverlayClose();
    expect(component.showCreateShopOverlayAuto() || component.showCreateShopOverlayManual()).toBe(
      false,
    );
  });

  it('closes create-shop overlay and signs out when shop setup is required', () => {
    const component = setup();
    authService.needsShopSetup.set(true);

    component.onCreateShopOverlayClose();

    expect(component.showCreateShopOverlayAuto() || component.showCreateShopOverlayManual()).toBe(
      false,
    );
    expect(authService.signOutAndRedirect).toHaveBeenCalledTimes(1);
    expect(component.isSigningOut()).toBe(false);
  });

  it('keeps create-shop overlay open and does not sign out when setup is optional', () => {
    const component = setup();
    authService.needsShopSetup.set(false);

    component.onOpenAddShop();
    expect(component.showCreateShopOverlayAuto() || component.showCreateShopOverlayManual()).toBe(
      true,
    );

    authService.needsShopSetup.set(false);
    component.onCreateShopOverlayClose();
    expect(component.showCreateShopOverlayAuto() || component.showCreateShopOverlayManual()).toBe(
      false,
    );
    expect(authService.signOutAndRedirect).not.toHaveBeenCalled();
  });

  it('opens and closes profile overlays from profile actions', () => {
    const component = setup();

    component.onOpenChangePassword();
    expect(component.showChangePasswordOverlay()).toBe(true);

    component.onProfileOverlayClose();
    expect(component.showChangePasswordOverlay()).toBe(false);
  });

  it('navigates to shop settings when manage shop is opened', () => {
    const component = setup();
    const router = TestBed.inject(Router);
    const navigateSpy = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);

    component.onOpenManageShop();

    expect(navigateSpy).toHaveBeenCalledWith('/shops/settings');
  });

  it('switches language and updates user profile language', () => {
    const component = setup();

    component.onLanguageSelected('hi-IN');

    expect(store.dispatch).toHaveBeenCalledWith(
      UsersActions.updateProfileRequested({
        payload: expect.objectContaining({ language: 'hi-IN' }),
      }),
    );
  });

  it('does not update language when selected language is already active', () => {
    const component = setup();
    store.dispatch.mockClear();

    component.onLanguageSelected('en-IN');

    expect(store.dispatch).not.toHaveBeenCalled();
    expect(authService.signOutAndRedirect).not.toHaveBeenCalled();
  });

  it('collapses the sidebar after a menu item requests auto-hide', () => {
    const component = setup();
    store.dispatch.mockClear();
    sidebarCollapsedSignal.set(false);
    sidebarPinnedSignal.set(false);

    component.onAutoHideSidebar();

    expect(store.dispatch).toHaveBeenCalledWith(
      expect.objectContaining({ collapsed: true, type: '[App Shell] Set Sidebar Collapsed' }),
    );
  });

  it('does not auto-hide the sidebar when it is pinned', () => {
    const component = setup();
    store.dispatch.mockClear();
    sidebarCollapsedSignal.set(false);
    sidebarPinnedSignal.set(true);

    component.onAutoHideSidebar();

    expect(store.dispatch).not.toHaveBeenCalled();
  });

  it('toggles sidebar pin state', () => {
    const component = setup();
    store.dispatch.mockClear();

    component.onToggleSidebarPin();

    expect(store.dispatch).toHaveBeenCalledWith(
      expect.objectContaining({ type: '[App Shell] Toggle Sidebar Pinned' }),
    );
  });

  it.each(['Owner', 'Manager', 'Staff'])(
    'lets an assigned %s open the shop menu and request a shop switch',
    (role) => {
      const currentSession = sessionSignal();
      const shops = currentSession.shops.map((shop) => ({ ...shop, role }));
      sessionSignal.set({ ...currentSession, shops });
      shopsSignal.set(shops);
      const component = setup();
      store.dispatch.mockClear();

      component.onToggleShopMenu();
      expect(component.isShopMenuOpen()).toBe(true);

      component.onSelectShop('shop-2');
      expect(store.dispatch).toHaveBeenCalledWith(
        ShopsActions.switchActiveShopRequested({ shopId: 'shop-2' }),
      );
      expect(store.dispatch).not.toHaveBeenCalledWith(
        ShopsActions.setDefaultShopRequested({ shopId: 'shop-2' }),
      );
      expect(component.isShopMenuOpen()).toBe(false);
    },
  );
  it.each([
    ['account/security', '?identity=pending'],
    ['billing/accounts/:id/coverage', ''],
  ])('allows a no-shop account to use %s and restores onboarding on return', async (route, query) => {
    sessionSignal.set({
      ...sessionSignal(),
      activeShopId: null,
      shops: [],
      user: { ...sessionSignal().user, email: null },
    });
    shopsSignal.set([]);
    authService.needsShopSetup.set(true);
    const fixture = createFixture();
    const router = TestBed.inject(Router);
    router.resetConfig([
      { path: route, component: AccountRouteStub },
      { path: 'dashboard', component: AccountRouteStub },
    ]);
    expect(fixture.nativeElement.querySelector('app-create-shop-overlay')).not.toBeNull();
    await router.navigateByUrl('/' + route.replace(':id', 'local-account') + query);
    fixture.detectChanges();
    expect(fixture.componentInstance.showCreateShopOverlayAuto()).toBe(false);
    expect(fixture.nativeElement.querySelector('app-create-shop-overlay')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Account content');
    expect(authService.signOutAndRedirect).not.toHaveBeenCalled();
    await router.navigateByUrl('/dashboard');
    fixture.detectChanges();
    expect(fixture.componentInstance.showCreateShopOverlayAuto()).toBe(true);
    expect(fixture.nativeElement.querySelector('app-create-shop-overlay')).not.toBeNull();
  });
  it('exposes Account security inside mandatory onboarding without creating membership or signing out', async () => {
    sessionSignal.set({
      ...sessionSignal(),
      activeShopId: null,
      shops: [],
      user: { ...sessionSignal().user, email: null },
    });
    shopsSignal.set([]);
    authService.needsShopSetup.set(true);
    const fixture = createFixture();
    await fixture.whenStable();
    const router = TestBed.inject(Router);
    router.resetConfig([{ path: 'account/security', component: AccountRouteStub }]);
    const button = Array.from(document.querySelectorAll('[role="dialog"] button')).find((element) =>
      element.textContent.includes('identity.manageIdentity'),
    ) as HTMLButtonElement;
    expect(button).toBeTruthy();
    const navigated = firstValueFrom(
      router.events.pipe(
        filter(
          (event) =>
            event instanceof NavigationEnd && event.urlAfterRedirects === '/account/security',
        ),
      ),
    );
    button.click();
    await navigated;
    fixture.detectChanges();
    expect(router.url).toBe('/account/security');
    expect(fixture.nativeElement.querySelector('app-create-shop-overlay')).toBeNull();
    expect(authService.signOutAndRedirect).not.toHaveBeenCalled();
    expect(store.dispatch).not.toHaveBeenCalledWith(
      expect.objectContaining({ type: ShopsActions.createShopRequested.type }),
    );
  });
  it('allows initial Account security navigation before a provider acquires any shop membership', async () => {
    sessionSignal.set({
      ...sessionSignal(),
      activeShopId: null,
      shops: [],
      user: { ...sessionSignal().user, email: null },
    });
    shopsSignal.set([]);
    authService.needsShopSetup.set(true);
    configureTestBed();
    const router = TestBed.inject(Router);
    router.resetConfig([
      {
        path: '',
        component: ShellComponent,
        children: [{ path: 'account/security', component: AccountRouteStub }],
      },
    ]);
    const harness = await RouterTestingHarness.create();
    const shell = await harness.navigateByUrl('/account/security', ShellComponent);
    expect(shell.showCreateShopOverlayAuto()).toBe(false);
    expect(harness.routeNativeElement?.querySelector('app-create-shop-overlay')).toBeNull();
    expect(harness.routeNativeElement?.textContent).toContain('Account content');
    expect(authService.signOutAndRedirect).not.toHaveBeenCalled();
  });
  it('preserves the existing first-shop setup wizard after membership is created', () => {
    authService.needsShopSetup.set(true);
    const fixture = createFixture();
    expect(fixture.componentInstance.showCreateShopOverlayAuto()).toBe(true);
    authService.needsShopSetup.set(false);
    fixture.detectChanges();
    expect(fixture.componentInstance.showCreateShopOverlayAuto()).toBe(true);
    expect(fixture.nativeElement.querySelector('app-create-shop-overlay')).not.toBeNull();
    fixture.componentInstance.onCreateShopOverlayClose();
    expect(authService.signOutAndRedirect).not.toHaveBeenCalled();
  });

  it('weaker_role_closes_protected_route: hides routed content the moment the tab leaves its scope', async () => {
    const fixture = createFixture();
    const router = TestBed.inject(Router);
    router.resetConfig([{ path: 'users', component: AccountRouteStub }]);
    await router.navigateByUrl('/users');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Account content');

    const context = TestBed.inject(ShopContextService);
    context.initialize({ userId: 'user-1', shopId: 'shop-1' });
    context.transition({ userId: 'user-1', shopId: 'shop-2' }, 'cross-tab', () => undefined);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).not.toContain('Account content');
    expect(fixture.nativeElement.querySelector('.shell-scope-transition')).not.toBeNull();
    expect(TestBed.inject(AppReloadService).restartAtAppRoot).toHaveBeenCalledTimes(1);
  });

  it('takes the person to sign in when the session ends without anyone navigating', () => {
    const endingSession = signal<AuthSession | null>(sessionSignal());
    const original = authService.session;
    Object.assign(authService, { session: endingSession });
    try {
      const fixture = createFixture();
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
      const context = TestBed.inject(ShopContextService);
      context.initialize({ userId: 'user-1', shopId: 'shop-1' });

      // A proactive renewal was refused: the session is cleared and nobody navigates.
      context.transition(null, 'sign-out', () => endingSession.set(null));
      fixture.detectChanges();

      expect(navigate).toHaveBeenCalledWith('/login');
      expect(fixture.nativeElement.querySelector('.shell-scope-transition')?.textContent).toContain('signedOut');
      expect(TestBed.inject(AppReloadService).restartAtAppRoot).not.toHaveBeenCalled();
    } finally {
      Object.assign(authService, { session: original });
    }
  });

  describe('cache safety notice', () => {
    const cacheState = signal<CacheSafetyState | 'checking'>('checking');
    const cacheSafety = { state: cacheState, reload: vi.fn() };

    function createWithCacheState(state: CacheSafetyState | 'checking') {
      cacheState.set(state);
      cacheSafety.reload.mockReset();
      configureTestBed();
      TestBed.overrideProvider(ProtectedCacheSafetyService, { useValue: cacheSafety });
      const fixture = TestBed.createComponent(ShellComponent);
      fixture.detectChanges();
      return fixture;
    }

    it.each(['checking', 'safe'] as const)('stays out of the way while %s', (state) => {
      const fixture = createWithCacheState(state);

      expect(fixture.nativeElement.querySelector('.shell-cache-notice')).toBeNull();
    });

    it.each([
      ['reloadRequired', 'shell.cacheSafety.reloadRequired'],
      ['blocked', 'shell.cacheSafety.blocked'],
    ] as const)('offers a reload when %s', (state, key) => {
      const fixture = createWithCacheState(state);
      const notice: HTMLElement | null = fixture.nativeElement.querySelector('.shell-cache-notice');

      expect(notice?.getAttribute('role')).toBe('alert');
      expect(notice?.textContent).toContain(key.split('.').pop());
      notice?.querySelector<HTMLButtonElement>('.shell-cache-notice-action')?.click();
      expect(cacheSafety.reload).toHaveBeenCalledTimes(1);
    });

    it('keeps routed content available: the notice never blocks work', async () => {
      const fixture = createWithCacheState('blocked');
      const router = TestBed.inject(Router);
      router.resetConfig([{ path: 'users', component: AccountRouteStub }]);
      await router.navigateByUrl('/users');
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('Account content');
    });
  });

  // eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
  describe('app update notice and offline pack', () => {
    const updateReady = signal(false);
    const unrecoverable = signal(false);
    const appUpdate = {
      updateReady,
      unrecoverable,
      applying: signal(false),
      applyErrorKey: signal<string | null>(null),
      applyUpdate: vi.fn(async () => undefined),
      reload: vi.fn(),
    };
    const packStatus = signal<OfflinePackStatus | null>(null);
    const reloadRequired = signal(false);
    const offlinePack = { status: packStatus, reloadRequired, release: vi.fn(async () => undefined) };

    function createWithUpdate() {
      appUpdate.applyUpdate.mockClear();
      appUpdate.reload.mockClear();
      offlinePack.release.mockClear();
      configureTestBed();
      TestBed.overrideProvider(OfflinePackUpdateService, { useValue: appUpdate });
      TestBed.overrideProvider(OfflinePackService, { useValue: offlinePack });
      const fixture = TestBed.createComponent(ShellComponent);
      fixture.detectChanges();
      return fixture;
    }

    afterEach(() => {
      updateReady.set(false);
      unrecoverable.set(false);
      packStatus.set(null);
      reloadRequired.set(false);
    });

    it('stays hidden until a new build is ready, then applies it only when asked', () => {
      const fixture = createWithUpdate();
      expect(fixture.nativeElement.querySelector('.shell-app-update')).toBeNull();

      updateReady.set(true);
      fixture.detectChanges();
      const notice: HTMLElement | null = fixture.nativeElement.querySelector('.shell-app-update');

      expect(notice?.getAttribute('role')).toBe('status');
      expect(notice?.textContent).toContain('ready');
      expect(appUpdate.applyUpdate).not.toHaveBeenCalled();
      notice?.querySelector<HTMLButtonElement>('.shell-app-update-action')?.click();
      expect(appUpdate.applyUpdate).toHaveBeenCalledTimes(1);
    });

    it('tells a tab that enabled offline under a newer build to update before going offline', () => {
      const fixture = createWithUpdate();
      reloadRequired.set(true);
      fixture.detectChanges();
      const notice: HTMLElement | null = fixture.nativeElement.querySelector('.shell-app-update');

      expect(notice?.textContent).toContain('offlineNeedsUpdate');
      notice?.querySelector<HTMLButtonElement>('.shell-app-update-action')?.click();
      expect(appUpdate.applyUpdate).toHaveBeenCalledTimes(1);
    });

    it('asks for a reload while online when the version is unrecoverable', () => {
      const fixture = createWithUpdate();
      unrecoverable.set(true);
      fixture.detectChanges();
      const notice: HTMLElement | null = fixture.nativeElement.querySelector('.shell-app-update');

      expect(notice?.getAttribute('role')).toBe('alert');
      expect(notice?.textContent).toContain('unrecoverable');
      notice?.querySelector<HTMLButtonElement>('.shell-app-update-action')?.click();
      expect(appUpdate.reload).toHaveBeenCalledTimes(1);
    });

    it('shows an enabled device whose offline files are incomplete, and lets the pack go when disabled', async () => {
      const fixture = createWithUpdate();
      const component = fixture.componentInstance;
      component.offlineDeviceSettings.set({
        shopId: 'shop-1',
        deviceId: 'device-1',
        label: '',
        enabled: true,
        enabledAt: null,
        enabledByUserId: null,
        enabledByUserName: null,
        lastCompleteSnapshotAt: null,
        lastApiVerifiedAt: null,
        lastSnapshotWarningMarker: null,
        lastReservedLease: null,
      });
      packStatus.set({
        state: 'incomplete',
        buildId: 'build-1',
        manifestHash: 'hash',
        persisted: true,
        lastCheckedAt: null,
        lastUpdatedAt: null,
      });
      fixture.detectChanges();

      const toggle: HTMLButtonElement | null = fixture.nativeElement.querySelector('.offline-sales-toggle');
      expect(toggle?.classList).toContain('is-incomplete');
      expect(toggle?.getAttribute('aria-label')).toContain('offlineSalesPackIncomplete');

      await component.onToggleOfflineSales();

      expect(offlinePack.release).toHaveBeenCalledTimes(1);
    });
  });
});
