import { computed, inject, Injectable } from '@angular/core';
import { Router } from '@angular/router';
import {
  LucideBanknote,
  LucideBriefcase,
  LucideClipboardList,
  LucideClock,
  LucideCreditCard,
  LucideFileSpreadsheet,
  LucideFileText,
  LucideHistory,
  LucideKeyRound,
  LucideLandmark,
  LucideLayers,
  LucideLayoutDashboard,
  LucideLogOut,
  LucidePackage,
  LucidePackagePlus,
  LucidePercent,
  LucideCirclePlus,
  LucideReceiptIndianRupee,
  LucideRefreshCw,
  LucideRotateCcw,
  LucideShield,
  LucideTrendingUp,
  LucideTruck,
  LucideUsers,
  LucideWallet,
  LucideWrench,
  type LucideIconData,
} from '@lucide/angular';
export interface ShellMenuItem {
  label?: string;
  icon?: string;
  routerLink?: string[];
  disabled?: boolean;
  items?: ShellMenuItem[];
  command?: (event?: unknown) => void;
}

import {
  NATIVE_LANGUAGE_NAMES,
  SUPPORTED_LANGUAGES,
  type SupportedLanguage,
} from '../i18n/language.constants';
import { LocalizationService } from '../i18n/localization.service';
import { ShopSubscriptionCueService } from '../../features/billing/status/shop-subscription-cue.service';
import { ShopPermissionsService } from './shop-permissions.service';
import { ShopGstCatalogueContextService } from '../../shared/gst/shop-gst-catalogue-context.service';

export interface ShellNavItem {
  readonly id: string;
  readonly label: string;
  readonly route: string;
  readonly icon: LucideIconData;
  readonly exact?: boolean;
  readonly shortcut?: readonly string[];
  readonly badgeDot?: boolean;
}

export interface ShellNavGroup {
  readonly id: string;
  readonly label: string;
  readonly items: readonly ShellNavItem[];
}

export interface ShellProfileAction {
  readonly id: string;
  readonly label: string;
  readonly icon: LucideIconData;
  readonly disabled?: boolean;
  readonly danger?: boolean;
  readonly run: () => void;
}

export interface ShellProfileCallbacks {
  onLanguageSelected: (language: SupportedLanguage) => void;
  closeMenus: () => void;
  isSigningOut: boolean;
  navigate: (path: string) => void;
  onSignOut: () => void;
  hasShops: boolean;
  onOpenAddShop: () => void;
  onOpenManageShop: () => void;
  onOpenChangePassword: () => void;
}

@Injectable({ providedIn: 'root' })
export class ShellMenuService {
  private readonly permissions = inject(ShopPermissionsService);
  private readonly gstContext = inject(ShopGstCatalogueContextService);

  private canUseGstReturns(): boolean {
    const capability = this.gstContext.capability();
    return this.permissions.isOwnerOrManagerOfActiveShop() && capability.status === 'ready' && capability.allowed;
  }
  private readonly router = inject(Router);
  private readonly localizationService = inject(LocalizationService);
  private readonly subscriptionCue = inject(ShopSubscriptionCueService);
  private readonly currentLanguage = this.localizationService.currentLanguage;

  readonly panelMenuPt = {
    root: { class: 'shell-panelmenu-root' },
  };

  readonly canCreateSale = computed(() => this.permissions.canManageSales());

  readonly navGroups = computed<readonly ShellNavGroup[]>(() => {
    this.currentLanguage();
    const groups: ShellNavGroup[] = [
      { id: 'sales', label: this.t('shell.navGroups.sales'), items: this.buildSalesItems() },
      { id: 'inventory', label: this.t('shell.navGroups.inventory'), items: this.buildInventoryItems() },
      { id: 'purchasing', label: this.t('shell.navGroups.purchasing'), items: this.buildPurchasingItems() },
      { id: 'finance', label: this.t('shell.navGroups.finance'), items: this.buildFinanceItems() },
      { id: 'shop-settings', label: this.t('shell.navGroups.shopSettings'), items: this.buildShopSettingsItems() },
    ];
    return groups.filter((group) => group.items.length > 0);
  });

  readonly mainMenuItems = computed<ShellMenuItem[]>(() => {
    this.currentLanguage();
    const items: ShellMenuItem[] = [
      this.menuLink('shell.dashboard', 'pi pi-home', '/dashboard'),
    ];
    const inventoryItems = this.inventoryMenuItems();
    if (inventoryItems.length > 0) {
      items.push({ label: this.t('shell.manageInventory'), icon: 'pi pi-box', items: inventoryItems });
    }
    const supplierItems = this.supplierMenuItems();
    if (supplierItems.length > 0) {
      items.push({ label: this.t('shell.manageSuppliers'), icon: 'pi pi-truck', items: supplierItems });
    }
    if (this.permissions.canManageCustomers()) {
      items.push(this.menuLink('shell.manageCustomers', 'pi pi-address-book', '/customers'));
    }
    if (this.permissions.canManageSales()) {
      items.push({ label: this.t('shell.manageSales'), icon: 'pi pi-shopping-cart', items: this.salesMenuItems() });
    }
    if (this.permissions.canManageExpenses()) {
      items.push(this.menuLink('shell.manageExpenses', 'pi pi-wallet', '/expenses'));
    }
    if (this.canUseGstReturns()) {
      items.push(this.menuLink('nav.gstReturns', 'pi pi-file', '/reports/gst'));
    }
    if (this.permissions.isOwnerOrManagerOfActiveShop()) {
      items.push(this.menuLink('tally.title', 'pi pi-file-export', '/reports/tally'));
    }
    if (this.permissions.isOwnerOfActiveShop()) {
      items.push(this.menuLink('shell.auditLog', 'pi pi-history', '/audit'));
    }
    items.push(this.menuLink('tills.title', 'pi pi-money-bill', '/tills'));
    items.push(this.menuLink('shell.subscription', 'pi pi-credit-card', '/billing'));
    return items;
  });

  readonly inventoryMenuItems = computed<ShellMenuItem[]>(() => {
    this.currentLanguage();
    if (!this.permissions.canViewInventory()) {
      return [];
    }
    const items: ShellMenuItem[] = [];
    if (this.permissions.isOwnerOrManagerOfActiveShop()) {
      items.push(
        this.menuLink('shell.addNewProduct', 'pi pi-plus-circle', '/inventory'),
        this.menuLink('shell.manageServices', 'pi pi-briefcase', '/services'),
        this.menuLink('shell.batchInventoryInbound', 'pi pi-plus', '/inventory/batch'),
        this.menuLink('shell.inventoryBatchesOverview', 'pi pi-list', '/inventory/batches'),
      );
    }
    items.push(this.menuLink('shell.inventoryAdjustments', 'pi pi-history', '/inventory/adjustments'));
    return items;
  });

  profileActions(actions: ShellProfileCallbacks): readonly ShellProfileAction[] {
    this.currentLanguage();
    const list: ShellProfileAction[] = [
      {
        id: 'security',
        label: this.t('identity.profileAndSecurity'),
        icon: LucideShield.icon,
        run: () => {
          actions.closeMenus();
          actions.navigate('/account/security');
        },
      },
      {
        id: 'users',
        label: this.t('shell.manageUsers'),
        icon: LucideUsers.icon,
        run: () => {
          actions.closeMenus();
          actions.navigate('/users');
        },
      },
      {
        id: 'password',
        label: this.t('shell.changePassword'),
        icon: LucideKeyRound.icon,
        run: () => actions.onOpenChangePassword(),
      },
    ];

    if (this.permissions.isOwnerOfActiveShop()) {
      list.push({
        id: 'add-shop',
        label: this.t('shell.addShop'),
        icon: LucideCirclePlus.icon,
        run: () => actions.onOpenAddShop(),
      });
    }

    if (this.permissions.isOwnerOrManagerOfActiveShop() && actions.hasShops) {
      list.push({
        id: 'manage-shop',
        label: this.t('shell.manageShop'),
        icon: LucideWrench.icon,
        run: () => actions.onOpenManageShop(),
      });
    }

    list.push({
      id: 'logout',
      label: this.t('shell.logout'),
      icon: LucideLogOut.icon,
      disabled: actions.isSigningOut,
      danger: true,
      run: () => actions.onSignOut(),
    });

    return list;
  }

  profileMenuItems(actions: ShellProfileCallbacks): ShellMenuItem[] {
    const currentLanguage = this.localizationService.currentLanguage();
    const mapped: ShellMenuItem[] = this.profileActions(actions)
      .filter((item) => item.id !== 'logout')
      .map((item) => ({ label: item.label, command: () => item.run() }));

    mapped.push({
      label: this.t('shell.language'),
      icon: 'pi pi-globe',
      items: SUPPORTED_LANGUAGES.map((language) => ({
        label: NATIVE_LANGUAGE_NAMES[language] ?? language,
        icon: currentLanguage === language ? 'pi pi-check' : '',
        command: () => actions.onLanguageSelected(language),
      })),
    });

    mapped.push({
      label: this.t('shell.logout'),
      icon: 'pi pi-sign-out',
      disabled: actions.isSigningOut,
      command: () => actions.onSignOut(),
    });
    return mapped;
  }

  private buildSalesItems(): ShellNavItem[] {
    const items: ShellNavItem[] = [
      {
        id: 'dashboard',
        label: this.t('shell.dashboard'),
        route: '/dashboard',
        icon: LucideLayoutDashboard.icon,
        exact: true,
        shortcut: ['Alt', 'Shift', 'D'],
      },
    ];
    const canManageSales = this.permissions.canManageSales();
    if (canManageSales) {
      items.push(
        {
          id: 'sales-history',
          label: this.t('shell.navLabels.salesHistory'),
          route: '/sales',
          icon: LucideReceiptIndianRupee.icon,
          exact: true,
          shortcut: ['Alt', 'Shift', 'S'],
        },
        {
          id: 'credit-notes',
          label: this.t('shell.navLabels.creditNotes'),
          route: '/sales/credit-notes',
          icon: LucideFileText.icon,
        },
      );
    }
    if (this.permissions.canManageCustomers()) {
      items.push({
        id: 'customers',
        label: this.t('shell.manageCustomers'),
        route: '/customers',
        icon: LucideUsers.icon,
        shortcut: ['Alt', 'Shift', 'C'],
      });
    }
    if (canManageSales) {
      items.push({
        id: 'offline-reconciliation',
        label: this.t('shell.navLabels.offlineSalesReview'),
        route: '/sales/offline-reconciliation',
        icon: LucideRefreshCw.icon,
      });
    }
    return items;
  }

  private buildInventoryItems(): ShellNavItem[] {
    const items: ShellNavItem[] = [];
    if (this.permissions.canViewInventory()) {
      if (this.permissions.isOwnerOrManagerOfActiveShop()) {
        items.push(
          {
            id: 'products',
            label: this.t('shell.addNewProduct'),
            route: '/inventory',
            icon: LucidePackage.icon,
            exact: true,
            shortcut: ['Alt', 'Shift', 'I'],
          },
          {
            id: 'services',
            label: this.t('shell.manageServices'),
            route: '/services',
            icon: LucideBriefcase.icon,
          },
          {
            id: 'batch-inbound',
            label: this.t('shell.navLabels.receiveStock'),
            route: '/inventory/batch',
            icon: LucidePackagePlus.icon,
          },
          {
            id: 'batches',
            label: this.t('shell.navLabels.stockBatches'),
            route: '/inventory/batches',
            icon: LucideLayers.icon,
          },
        );
      }
      items.push(
        {
          id: 'adjustments',
          label: this.t('shell.navLabels.stockAdjustments'),
          route: '/inventory/adjustments',
          icon: LucideClock.icon,
        },
      );
    }
    return items;
  }

  private buildPurchasingItems(): ShellNavItem[] {
    const items: ShellNavItem[] = [];
    if (this.permissions.canViewInventory()) {
      items.push({
        id: 'purchase-orders',
        label: this.t('shell.navLabels.purchaseOrders'),
        route: '/inventory/purchase-orders',
        icon: LucideClipboardList.icon,
        shortcut: ['Alt', 'Shift', 'P'],
      });
    }
    if (this.permissions.isOwnerOrManagerOfActiveShop()) {
      items.push({
        id: 'supplier-bills',
        label: this.t('supplierBills.title'),
        route: '/supplier-bills',
        icon: LucideClipboardList.icon,
      });
    }
    if (this.permissions.canManageSuppliers()) {
      items.push(
        {
          id: 'suppliers',
          label: this.t('shell.navLabels.suppliers'),
          route: '/suppliers',
          icon: LucideTruck.icon,
        },
        {
          id: 'supplier-returns',
          label: this.t('shell.navLabels.supplierReturns'),
          route: '/supplier-returns',
          icon: LucideRotateCcw.icon,
        },
      );
    }
    return items;
  }

  private buildFinanceItems(): ShellNavItem[] {
    const items: ShellNavItem[] = [
      {
        id: 'tills',
        label: this.t('tills.title'),
        route: '/tills',
        icon: LucideBanknote.icon,
        shortcut: ['Alt', 'Shift', 'T'],
      },
    ];
    if (this.permissions.canManageExpenses()) {
      items.push({
        id: 'expenses',
        label: this.t('shell.manageExpenses'),
        route: '/expenses',
        icon: LucideWallet.icon,
        shortcut: ['Alt', 'Shift', 'E'],
      });
    }
    if (this.permissions.isOwnerOfActiveShop()) {
      items.push({
        id: 'bank-accounts',
        label: this.t('shell.navLabels.bankAccounts'),
        route: '/bank-accounts',
        icon: LucideLandmark.icon,
      });
    }
    if (this.permissions.canManageSales() && this.permissions.isOwnerOrManagerOfActiveShop()) {
      items.push({
        id: 'profit-loss',
        label: this.t('shell.navLabels.profitLoss'),
        route: '/sales/profit-loss',
        icon: LucideTrendingUp.icon,
      });
    }
    if (this.canUseGstReturns()) {
      items.push(
        {
          id: 'gst-returns',
          label: this.t('nav.gstReturns'),
          route: '/reports/gst',
          icon: LucideFileSpreadsheet.icon,
        },
      );
    }
    if (this.permissions.isOwnerOrManagerOfActiveShop()) {
      items.push(
        {
          id: 'tally',
          label: this.t('tally.title'),
          route: '/reports/tally',
          icon: LucideFileText.icon,
        },
      );
    }
    return items;
  }

  private buildShopSettingsItems(): ShellNavItem[] {
    const items: ShellNavItem[] = [];
    if (this.permissions.canManageDiscounts()) {
      items.push({
        id: 'discounts',
        label: this.t('shell.navLabels.discountRules'),
        route: '/discounts',
        icon: LucidePercent.icon,
      });
    }
    if (this.permissions.isOwnerOfActiveShop()) {
      items.push({
        id: 'audit-log',
        label: this.t('shell.auditLog'),
        route: '/audit',
        icon: LucideHistory.icon,
      });
    }
    items.push({
      id: 'subscription',
      label: this.t('shell.subscription'),
      route: '/billing',
      icon: LucideCreditCard.icon,
      badgeDot: this.subscriptionCue.needsAttention(),
    });
    return items;
  }

  private supplierMenuItems(): ShellMenuItem[] {
    const items: ShellMenuItem[] = [];
    if (this.permissions.canManageSuppliers()) {
      items.push(this.menuLink('suppliers.supplierDirectory', 'pi pi-truck', '/suppliers'));
    }
    if (this.permissions.canViewInventory()) {
      items.push(this.menuLink('shell.purchaseOrders', 'pi pi-list', '/inventory/purchase-orders'));
    }
    if (this.permissions.isOwnerOrManagerOfActiveShop()) {
      items.push(this.menuLink('supplierBills.title', 'pi pi-file', '/supplier-bills'));
    }
    return items;
  }

  private salesMenuItems(): ShellMenuItem[] {
    if (!this.permissions.canManageSales()) {
      return [];
    }
    const items: ShellMenuItem[] = [
      this.menuLink('shell.newSale', 'pi pi-plus-circle', '/sales/new'),
      this.menuLink('shell.salesHistory', 'pi pi-list', '/sales'),
      this.menuLink('shell.creditNotes', 'pi pi-file-edit', '/sales/credit-notes'),
      this.menuLink('shell.offlineReconciliation', 'pi pi-sync', '/sales/offline-reconciliation'),
    ];
    if (this.permissions.isOwnerOrManagerOfActiveShop()) {
      items.push(this.menuLink('shell.profitLossReport', 'pi pi-chart-line', '/sales/profit-loss'));
    }
    return items;
  }

  private menuLink(labelKey: string, icon: string, route: string): ShellMenuItem {
    return {
      label: this.t(labelKey),
      icon,
      routerLink: [route],
      command: () => void this.router.navigate([route]),
    };
  }

  private t(key: string): string {
    return this.localizationService.translate(key);
  }
}
