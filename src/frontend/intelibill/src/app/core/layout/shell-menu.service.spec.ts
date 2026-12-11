import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { RouterTestingModule } from '@angular/router/testing';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { ShopGstCatalogueContextService, type GstReturnsCapability } from '../../shared/gst/shop-gst-catalogue-context.service';
import { LocalizationService } from '../i18n/localization.service';
import { ShopSubscriptionCueService } from '../../features/billing/status/shop-subscription-cue.service';
import { ShopPermissionsService } from './shop-permissions.service';
import { ShellMenuService, type ShellMenuItem as MenuItem } from './shell-menu.service';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('ShellMenuService', () => {
  const roleSignal = signal('Owner');
  const activeShopId = signal<string | null>('shop-a');
  const currentLanguage = signal('en');
  const needsAttention = signal(false);
  const capability = signal<GstReturnsCapability>({ status: 'ready', allowed: true });

  const permissionsService = {
    isOwnerOfActiveShop: computed(() => ['owner'].includes(roleSignal().toLowerCase())),
    isOwnerOrManagerOfActiveShop: computed(() =>
      ['owner', 'manager'].includes(roleSignal().toLowerCase()),
    ),
    canManageSuppliers: computed(() => roleSignal().toLowerCase() === 'owner'),
    canManageCustomers: computed(() => ['owner', 'manager'].includes(roleSignal().toLowerCase())),
    canManageSales: computed(() => true),
    canManageExpenses: computed(() => ['owner', 'manager'].includes(roleSignal().toLowerCase())),
    canManageDiscounts: computed(() => ['owner', 'manager'].includes(roleSignal().toLowerCase())),
    canManageServices: computed(() => ['owner', 'manager'].includes(roleSignal().toLowerCase())),
    canManageBankAccounts: computed(() => roleSignal().toLowerCase() === 'owner'),
    canViewInventory: computed(() => true),
    activeShopId: computed(() => activeShopId()),
  } as unknown as ShopPermissionsService;

  const localizationService = {
    currentLanguage,
    translate: (key: string) => `i18n:${key}`,
  };

  beforeEach(() => {
    roleSignal.set('Owner');
    activeShopId.set('shop-a');
    currentLanguage.set('en');
    needsAttention.set(false);
    capability.set({ status: 'ready', allowed: true });
    TestBed.resetTestingModule();
  });

  function createService(): ShellMenuService {
    TestBed.configureTestingModule({
      imports: [RouterTestingModule.withRoutes([])],
      providers: [
        ShellMenuService,
        { provide: ShopGstCatalogueContextService, useValue: { capability } },
        { provide: ShopPermissionsService, useValue: permissionsService },
        { provide: LocalizationService, useValue: localizationService },
        { provide: ShopSubscriptionCueService, useValue: { needsAttention } },
      ],
    });

    return TestBed.inject(ShellMenuService);
  }

  function hasLabel(menuItems: MenuItem[], label: string): boolean {
    return menuItems.some((item) => item.label === label);
  }

  function profileLabels(service: ShellMenuService): (string | undefined)[] {
    return service
      .profileMenuItems({
        onLanguageSelected: vi.fn(),
        closeMenus: vi.fn(),
        isSigningOut: false,
        navigate: vi.fn(),
        onSignOut: vi.fn(),
        hasShops: true,
        onOpenAddShop: vi.fn(),
        onOpenManageShop: vi.fn(),
        onOpenChangePassword: vi.fn(),
      })
      .map((item) => item.label);
  }

  it('builds owner main and inventory menus', () => {
    const service = createService();
    roleSignal.set('Owner');

    expect(hasLabel(service.mainMenuItems(), 'i18n:shell.dashboard')).toBe(true);
    expect(hasLabel(service.mainMenuItems(), 'i18n:shell.manageInventory')).toBe(true);
    expect(hasLabel(service.mainMenuItems(), 'i18n:shell.manageSuppliers')).toBe(true);
    expect(hasLabel(service.mainMenuItems(), 'i18n:shell.manageCustomers')).toBe(true);
    expect(hasLabel(service.mainMenuItems(), 'i18n:shell.manageSales')).toBe(true);
    expect(hasLabel(service.mainMenuItems(), 'i18n:shell.manageExpenses')).toBe(true);

    const supplierItems = service
      .mainMenuItems()
      .find((item) => item.label === 'i18n:shell.manageSuppliers')?.items as MenuItem[];
    expect(supplierItems).toBeDefined();
    expect(hasLabel(supplierItems, 'i18n:suppliers.supplierDirectory')).toBe(true);
    expect(hasLabel(supplierItems, 'i18n:shell.purchaseOrders')).toBe(true);

    const inventoryItems = service.inventoryMenuItems();
    expect(hasLabel(inventoryItems, 'i18n:shell.addNewProduct')).toBe(true);
    expect(hasLabel(inventoryItems, 'i18n:shell.purchaseOrders')).toBe(false);
    expect(hasLabel(inventoryItems, 'i18n:shell.manageServices')).toBe(true);
    expect(hasLabel(inventoryItems, 'i18n:shell.batchInventoryInbound')).toBe(true);
    expect(hasLabel(inventoryItems, 'i18n:shell.inventoryBatchesOverview')).toBe(true);
    expect(hasLabel(inventoryItems, 'i18n:shell.inventoryAdjustments')).toBe(true);

    const poItem = supplierItems.find((item) => item.label === 'i18n:shell.purchaseOrders');
    expect(poItem).toBeDefined();
    const router = TestBed.inject(Router);
    const navigateSpy = vi.spyOn(router, 'navigate');
    poItem?.command?.({});
    expect(navigateSpy).toHaveBeenCalledWith(['/inventory/purchase-orders']);
  });

  it('places every owner destination in its compact group', () => {
    const service = createService();
    const groups = Object.fromEntries(service.navGroups().map((group) => [group.id, group.items.map((item) => item.route)]));
    expect(groups).toEqual({
      sales: ['/dashboard', '/sales', '/sales/credit-notes', '/customers', '/sales/offline-reconciliation'],
      inventory: ['/inventory', '/services', '/inventory/batch', '/inventory/batches', '/inventory/adjustments'],
      purchasing: ['/inventory/purchase-orders', '/supplier-bills', '/suppliers', '/supplier-returns'],
      finance: ['/tills', '/expenses', '/bank-accounts', '/sales/profit-loss', '/reports/gst', '/reports/tally'],
      'shop-settings': ['/discounts', '/audit', '/billing'],
    });
  });

  it('hides owner-only sections for staff while keeping adjustments', () => {
    const service = createService();
    roleSignal.set('Staff');

    const supplierItems = service
      .mainMenuItems()
      .find((item) => item.label === 'i18n:shell.manageSuppliers')?.items as MenuItem[];
    expect(supplierItems).toBeDefined();
    expect(hasLabel(supplierItems, 'i18n:suppliers.supplierDirectory')).toBe(false);
    expect(hasLabel(supplierItems, 'i18n:shell.purchaseOrders')).toBe(true);
    expect(hasLabel(service.mainMenuItems(), 'i18n:shell.manageCustomers')).toBe(false);
    expect(hasLabel(service.mainMenuItems(), 'i18n:shell.manageExpenses')).toBe(false);

    const inventoryItems = service.inventoryMenuItems();
    expect(hasLabel(inventoryItems, 'i18n:shell.addNewProduct')).toBe(false);
    expect(hasLabel(inventoryItems, 'i18n:shell.purchaseOrders')).toBe(false);
    expect(hasLabel(inventoryItems, 'i18n:shell.manageServices')).toBe(false);
    expect(hasLabel(inventoryItems, 'i18n:shell.batchInventoryInbound')).toBe(false);
    expect(hasLabel(inventoryItems, 'i18n:shell.inventoryBatchesOverview')).toBe(false);
    expect(hasLabel(inventoryItems, 'i18n:shell.inventoryAdjustments')).toBe(true);
  });

  it('shows Profit & Loss to Owner and Manager, but not to Staff in sales menu', () => {
    const service = createService();

    // Owner
    roleSignal.set('Owner');
    const ownerSalesItems = service
      .mainMenuItems()
      .find((item) => item.label === 'i18n:shell.manageSales')?.items as MenuItem[];
    expect(ownerSalesItems).toBeDefined();
    expect(hasLabel(ownerSalesItems, 'i18n:shell.newSale')).toBe(true);
    expect(hasLabel(ownerSalesItems, 'i18n:shell.salesHistory')).toBe(true);
    expect(hasLabel(ownerSalesItems, 'i18n:shell.creditNotes')).toBe(true);
    expect(hasLabel(ownerSalesItems, 'i18n:shell.offlineReconciliation')).toBe(true);
    expect(hasLabel(ownerSalesItems, 'i18n:shell.profitLossReport')).toBe(true);

    // Manager
    roleSignal.set('Manager');
    const managerSalesItems = service
      .mainMenuItems()
      .find((item) => item.label === 'i18n:shell.manageSales')?.items as MenuItem[];
    expect(managerSalesItems).toBeDefined();
    expect(hasLabel(managerSalesItems, 'i18n:shell.newSale')).toBe(true);
    expect(hasLabel(managerSalesItems, 'i18n:shell.salesHistory')).toBe(true);
    expect(hasLabel(managerSalesItems, 'i18n:shell.creditNotes')).toBe(true);
    expect(hasLabel(managerSalesItems, 'i18n:shell.offlineReconciliation')).toBe(true);
    expect(hasLabel(managerSalesItems, 'i18n:shell.profitLossReport')).toBe(true);

    // Staff
    roleSignal.set('Staff');
    const staffSalesItems = service
      .mainMenuItems()
      .find((item) => item.label === 'i18n:shell.manageSales')?.items as MenuItem[];
    expect(staffSalesItems).toBeDefined();
    expect(hasLabel(staffSalesItems, 'i18n:shell.newSale')).toBe(true);
    expect(hasLabel(staffSalesItems, 'i18n:shell.salesHistory')).toBe(true);
    expect(hasLabel(staffSalesItems, 'i18n:shell.creditNotes')).toBe(true);
    expect(hasLabel(staffSalesItems, 'i18n:shell.offlineReconciliation')).toBe(true);
    expect(hasLabel(staffSalesItems, 'i18n:shell.profitLossReport')).toBe(false);
  });

  it('opens the offline reconciliation console from the sales menu', () => {
    const service = createService();
    roleSignal.set('Staff');

    const salesItems = service
      .mainMenuItems()
      .find((item) => item.label === 'i18n:shell.manageSales')?.items as MenuItem[];
    const consoleItem = salesItems.find((item) => item.label === 'i18n:shell.offlineReconciliation');
    expect(consoleItem?.routerLink).toEqual(['/sales/offline-reconciliation']);

    const navigateSpy = vi.spyOn(TestBed.inject(Router), 'navigate');
    consoleItem?.command?.({});
    expect(navigateSpy).toHaveBeenCalledWith(['/sales/offline-reconciliation']);
  });

  it.each([
    {
      role: 'Owner',
      labels: [
        'i18n:identity.profileAndSecurity',
        'i18n:shell.manageUsers',
        'i18n:shell.changePassword',
        'i18n:shell.addShop',
        'i18n:shell.manageShop',
        'i18n:shell.language',
        'i18n:shell.logout',
      ],
    },
    {
      role: 'Manager',
      labels: [
        'i18n:identity.profileAndSecurity',
        'i18n:shell.manageUsers',
        'i18n:shell.changePassword',
        'i18n:shell.manageShop',
        'i18n:shell.language',
        'i18n:shell.logout',
      ],
    },
    {
      role: 'Staff',
      labels: [
        'i18n:identity.profileAndSecurity',
        'i18n:shell.manageUsers',
        'i18n:shell.changePassword',
        'i18n:shell.language',
        'i18n:shell.logout',
      ],
    },
  ])('builds exact $role profile controls without duplicate billing accounts entry', ({ role, labels }) => {
    const service = createService();
    roleSignal.set(role);

    expect(profileLabels(service)).toEqual(labels);
  });

  it.each(['Owner', 'Manager', 'Staff'])('exposes one unified Subscription entry under Shop settings for %s', (role) => {
    const service = createService();
    roleSignal.set(role);

    const storeGroup = service.navGroups().find((group) => group.id === 'shop-settings');
    const subItem = storeGroup?.items.find((item) => item.id === 'subscription');
    expect(subItem?.label).toBe('i18n:shell.subscription');
    expect(subItem?.route).toBe('/billing');
    expect(subItem?.badgeDot).toBe(false);

    needsAttention.set(true);
    const updatedSub = service.navGroups().find((group) => group.id === 'shop-settings')?.items.find((item) => item.id === 'subscription');
    expect(updatedSub?.badgeDot).toBe(true);

    const legacySub = service.mainMenuItems().find((item) => item.label === 'i18n:shell.subscription');
    expect(legacySub?.routerLink).toEqual(['/billing']);
    const navigateSpy = vi.spyOn(TestBed.inject(Router), 'navigate');
    legacySub?.command?.({});
    expect(navigateSpy).toHaveBeenCalledWith(['/billing']);
    expect(profileLabels(service)).not.toContain('i18n:shell.billingAccounts');
  });

  it('keeps the unified Shop settings Subscription destination reachable even without an active shop', () => {
    const service = createService();
    activeShopId.set(null);

    const storeGroup = service.navGroups().find((group) => group.id === 'shop-settings');
    expect(storeGroup?.items.some((item) => item.id === 'subscription' && item.route === '/billing')).toBe(true);
    expect(hasLabel(service.mainMenuItems(), 'i18n:shell.subscription')).toBe(true);
  });

  it('shows GST Returns entry to Owner and Manager, but hides it from Staff', () => {
    const service = createService();

    for (const role of ['Owner', 'Manager']) {
      roleSignal.set(role);
      const moneyGroup = service.navGroups().find((group) => group.id === 'finance');
      const gstNav = moneyGroup?.items.find((item) => item.id === 'gst-returns');
      expect(gstNav?.label).toBe('i18n:nav.gstReturns');
      expect(gstNav?.route).toBe('/reports/gst');
      expect(hasLabel(service.mainMenuItems(), 'i18n:nav.gstReturns')).toBe(true);
    }

    roleSignal.set('Staff');
    const moneyGroup = service.navGroups().find((group) => group.id === 'finance');
    expect(moneyGroup?.items.some((item) => item.id === 'gst-returns')).toBe(false);
    expect(hasLabel(service.mainMenuItems(), 'i18n:nav.gstReturns')).toBe(false);
  });

  it('hides GST Returns until the current shop is eligible', () => {
    const service = createService();
    for (const state of [{ status: 'loading' }, { status: 'error' }, { status: 'ready', allowed: false }] as const) {
      capability.set(state);
      expect(service.navGroups().find((group) => group.id === 'finance')?.items.some((item) => item.id === 'gst-returns')).toBe(false);
      expect(hasLabel(service.mainMenuItems(), 'i18n:nav.gstReturns')).toBe(false);
    }
  });

  it('shows Audit log entry to Owner only, hiding it from Manager and Staff', () => {
    const service = createService();

    roleSignal.set('Owner');
    const ownerStoreGroup = service.navGroups().find((group) => group.id === 'shop-settings');
    const auditNav = ownerStoreGroup?.items.find((item) => item.id === 'audit-log');
    expect(auditNav?.label).toBe('i18n:shell.auditLog');
    expect(auditNav?.route).toBe('/audit');
    expect(hasLabel(service.mainMenuItems(), 'i18n:shell.auditLog')).toBe(true);

    for (const role of ['Manager', 'Staff']) {
      roleSignal.set(role);
      const storeGroup = service.navGroups().find((group) => group.id === 'shop-settings');
      expect(storeGroup?.items.some((item) => item.id === 'audit-log')).toBe(false);
      expect(hasLabel(service.mainMenuItems(), 'i18n:shell.auditLog')).toBe(false);
    }
  });
});
