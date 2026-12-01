import { CurrencyPipe, DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import {
  IbButtonDirective,
  IbCardComponent,
  IbEmptyStateComponent,
  IbErrorBannerComponent,
  IbKbdComponent,
  IbPageHeaderComponent,
  IbShortcutRegistryService,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import {
  LucideArrowRight,
  LucideClipboardList,
  LucideDynamicIcon,
  type LucideIconData,
  LucidePlus,
  LucideRefreshCw,
  LucideShoppingCart,
  LucideTrendingUp,
  LucideWallet,
} from '@lucide/angular';

import { ShopPermissionsService } from '../../../../core/layout/shop-permissions.service';
import { PageSkeletonComponent } from '../../../../shared/components/page-skeleton/page-skeleton.component';
import { DashboardAlertDto, DashboardDto } from '../../services/dashboard.models';
import { DashboardService } from '../../services/dashboard.service';
import { DashboardChartComponent } from './components/dashboard-chart.component';
import { DashboardKpiCardsComponent } from './components/dashboard-kpi-cards.component';
import { OfflineSalesQueueSyncService } from '../../../sales/services/offline-sales-queue-sync.service';
import type { OfflineSalesVisibleQueueCounts } from '../../../sales/utils/offline-sale-sync.mapper';

type DashboardPeriod = 'last7' | 'last30' | 'custom';

interface DashboardQuickAction {
  readonly labelKey: string;
  readonly icon: LucideIconData;
  readonly route: string;
  readonly testId: string;
  readonly primary?: boolean;
  readonly shortcut?: string;
}

interface DashboardDisplayAlert {
  readonly id: string;
  readonly badgeLabel?: string;
  readonly badgeLabelKey?: string;
  readonly tagTone: IbTagTone;
  readonly message: string;
  readonly actionRoute: string;
  readonly testId: string;
}

interface TranslatableText {
  readonly key: string;
  readonly params?: Record<string, unknown>;
}

function formatDateOnly(date: Date): string {
  const year = date.getFullYear();
  const month = `${date.getMonth() + 1}`.padStart(2, '0');
  const day = `${date.getDate()}`.padStart(2, '0');
  return `${year}-${month}-${day}`;
}

function parseDateOnly(value: string): Date | null {
  if (!value) {
    return null;
  }
  const parsed = new Date(`${value}T00:00:00`);
  return Number.isNaN(parsed.getTime()) ? null : parsed;
}

function formatOfflineQueueSummary(counts: OfflineSalesVisibleQueueCounts): string {
  const parts: string[] = [];
  if (counts.pending > 0) {
    parts.push(`${counts.pending} pending`);
  }
  if (counts.failed > 0) {
    parts.push(`${counts.failed} failed sync`);
  }
  if (counts.warning > 0) {
    parts.push(`${counts.warning} warning`);
  }
  if (counts.needsReview > 0) {
    parts.push(`${counts.needsReview} needs review`);
  }
  return parts.join(', ');
}

@Component({
  selector: 'app-dashboard-page',
  standalone: true,
  imports: [
    CurrencyPipe,
    DatePipe,
    FormsModule,
    PageSkeletonComponent,
    IbButtonDirective,
    IbCardComponent,
    IbEmptyStateComponent,
    IbErrorBannerComponent,
    IbKbdComponent,
    IbPageHeaderComponent,
    IbTagComponent,
    LucideArrowRight,
    LucideDynamicIcon,
    LucideRefreshCw,
    DashboardChartComponent,
    DashboardKpiCardsComponent,
    TranslocoPipe,
  ],
  templateUrl: './dashboard-page.component.html',
  styleUrl: './dashboard-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardPageComponent {
  private readonly dashboardService = inject(DashboardService);
  private readonly permissions = inject(ShopPermissionsService);
  private readonly router = inject(Router);
  private readonly offlineSalesQueueSync = inject(OfflineSalesQueueSyncService);
  private readonly shortcuts = inject(IbShortcutRegistryService);
  private readonly transloco = inject(TranslocoService);
  private readonly destroyRef = inject(DestroyRef);

  readonly dashboard = signal<DashboardDto | null>(null);
  readonly isLoading = signal(false);
  readonly errorMessage = signal('');
  readonly selectedPeriod = signal<DashboardPeriod>('last30');
  customFrom: Date | null = null;
  customTo: Date | null = null;
  customFromIso = '';
  customToIso = '';

  readonly pendingPurchaseOrderAlerts = computed(
    () => this.dashboard()?.alerts.filter((alert) => alert.alertType === 'PendingPurchaseOrder') ?? [],
  );
  readonly expiringBatchAlerts = computed(
    () => this.dashboard()?.alerts.filter((alert) => alert.alertType === 'ExpiringBatch') ?? [],
  );
  readonly lowStockAlerts = computed(
    () => this.dashboard()?.alerts.filter((alert) => alert.alertType === 'LowStock') ?? [],
  );
  readonly offlineQueueCounts = this.offlineSalesQueueSync.visibleCounts;
  readonly offlineQueueActionableCount = computed(() => {
    const c = this.offlineQueueCounts();
    return c.pending + c.failed + c.warning + c.needsReview;
  });

  readonly displayAlerts = computed((): DashboardDisplayAlert[] => {
    const alerts: DashboardDisplayAlert[] = [];
    for (const alert of this.lowStockAlerts()) {
      alerts.push(this.toDisplayAlert(alert, 'warn', 'low-stock-alert-row'));
    }
    for (const alert of this.expiringBatchAlerts()) {
      alerts.push(this.toDisplayAlert(alert, 'danger', 'dashboard-alert-row'));
    }
    for (const alert of this.pendingPurchaseOrderAlerts()) {
      alerts.push(this.toDisplayAlert(alert, 'info', 'dashboard-alert-row'));
    }
    if (this.offlineQueueActionableCount() > 0) {
      alerts.push({
        id: 'offline-queue',
        badgeLabelKey: 'dashboard.offlineQueue.title',
        tagTone: 'primary',
        message: formatOfflineQueueSummary(this.offlineQueueCounts()),
        actionRoute: '/sales',
        testId: 'offline-queue-alert-row',
      });
    }
    return alerts;
  });

  readonly quickActions: readonly DashboardQuickAction[] = [
    {
      labelKey: 'dashboard.quickActions.newSale',
      icon: LucideShoppingCart.icon,
      route: '/sales/new',
      testId: 'dashboard-quick-action-sales-new',
      primary: true,
      shortcut: 'N',
    },
    {
      labelKey: 'dashboard.quickActions.addInventory',
      icon: LucidePlus.icon,
      route: '/inventory/batch',
      testId: 'dashboard-quick-action-inventory-batch',
    },
    {
      labelKey: 'dashboard.quickActions.expenses',
      icon: LucideWallet.icon,
      route: '/expenses',
      testId: 'dashboard-quick-action-expenses',
    },
    {
      labelKey: 'dashboard.quickActions.purchaseOrders',
      icon: LucideClipboardList.icon,
      route: '/inventory/purchase-orders',
      testId: 'dashboard-quick-action-purchase-orders',
    },
    {
      labelKey: 'dashboard.quickActions.profitLoss',
      icon: LucideTrendingUp.icon,
      route: '/sales/profit-loss',
      testId: 'dashboard-quick-action-profit-loss',
    },
  ];

  readonly greeting = computed<TranslatableText>(() => {
    const shopName = this.permissions.activeShop()?.shopName ?? '';
    const hour = new Date().getHours();
    if (hour < 12) {
      return { key: 'dashboard.header.greetingMorning', params: { shopName } };
    }
    if (hour < 17) {
      return { key: 'dashboard.header.greetingAfternoon', params: { shopName } };
    }
    return { key: 'dashboard.header.greetingEvening', params: { shopName } };
  });

  readonly dashboardStatus = computed<TranslatableText>(() => {
    const activeDashboard = this.dashboard();
    if (!activeDashboard) {
      return { key: 'dashboard.status.ready' };
    }
    return { key: 'dashboard.status.salesCount', params: { count: activeDashboard.salesCount } };
  });

  constructor() {
    this.registerShortcuts();
    this.loadDashboard();
    void this.offlineSalesQueueSync.refreshActiveStatusCounts();
  }

  refreshDashboard(): void {
    this.loadDashboard();
    void this.offlineSalesQueueSync.refreshActiveStatusCounts();
  }

  setPeriod(period: DashboardPeriod): void {
    this.selectedPeriod.set(period);
    if (period !== 'custom' || (this.customFrom && this.customTo)) {
      this.loadDashboard();
    }
  }

  onCustomFromInput(value: string): void {
    this.customFromIso = value;
    this.customFrom = parseDateOnly(value);
    this.onCustomRangeChanged();
  }

  onCustomToInput(value: string): void {
    this.customToIso = value;
    this.customTo = parseDateOnly(value);
    this.onCustomRangeChanged();
  }

  onCustomRangeChanged(): void {
    if (this.selectedPeriod() !== 'custom' || !this.customFrom || !this.customTo) {
      return;
    }
    if (this.customFrom > this.customTo) {
      return;
    }
    this.loadDashboard();
  }

  formattedDateRange(startDate: string, endDate: string): string {
    const start = parseDateOnly(startDate);
    const end = parseDateOnly(endDate);
    if (!start || !end) {
      return `${startDate} – ${endDate}`;
    }
    const formatter = new Intl.DateTimeFormat('en-IN', {
      day: 'numeric',
      month: 'short',
      year: 'numeric',
    });
    return `${formatter.format(start)} – ${formatter.format(end)}`;
  }

  openAlert(alert: Pick<DashboardAlertDto, 'actionRoute'>): void {
    void this.router.navigateByUrl(alert.actionRoute);
  }

  openAlertRoute(route: string): void {
    void this.router.navigateByUrl(route);
  }

  openQuickAction(route: string): void {
    void this.router.navigateByUrl(route);
  }

  private registerShortcuts(): void {
    const group = this.transloco.translate('shell.shortcutGroups.screen');
    this.shortcuts.registerMany(
      [
        {
          id: 'dashboard-refresh',
          keys: 'r',
          displayKeys: ['R'],
          label: this.transloco.translate('sales.offlineReconciliation.refresh'),
          group,
          run: () => this.refreshDashboard(),
        },
        {
          id: 'dashboard-new-sale',
          keys: 'n',
          displayKeys: ['N'],
          label: this.transloco.translate('dashboard.quickActions.newSale'),
          group,
          run: () => this.openQuickAction('/sales/new'),
        },
      ],
      this.destroyRef,
    );
  }

  private loadDashboard(): void {
    this.isLoading.set(true);
    this.errorMessage.set('');
    this.dashboardService
      .getDashboard(this.buildQueryParams())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (dashboard) => {
          this.dashboard.set(dashboard);
          this.isLoading.set(false);
        },
        error: () => {
          this.errorMessage.set('dashboard.errors.loadFailed');
          this.isLoading.set(false);
        },
      });
  }

  private buildQueryParams(): { from?: string; to?: string } {
    const period = this.selectedPeriod();
    const now = new Date();
    const today = new Date(now.getFullYear(), now.getMonth(), now.getDate());
    if (period === 'last7') {
      const from = new Date(today);
      from.setDate(from.getDate() - 6);
      return { from: formatDateOnly(from), to: formatDateOnly(today) };
    }
    if (period === 'last30') {
      const from = new Date(today);
      from.setDate(from.getDate() - 29);
      return { from: formatDateOnly(from), to: formatDateOnly(today) };
    }
    if (!this.customFrom || !this.customTo || this.customFrom > this.customTo) {
      return {};
    }
    return { from: formatDateOnly(this.customFrom), to: formatDateOnly(this.customTo) };
  }

  private toDisplayAlert(
    alert: DashboardAlertDto,
    tagTone: IbTagTone,
    testId: string,
  ): DashboardDisplayAlert {
    return {
      id: `${alert.alertType}-${alert.actionRoute}-${alert.message}`,
      badgeLabel: alert.title,
      tagTone,
      message: alert.message,
      actionRoute: alert.actionRoute,
      testId,
    };
  }
}
