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
  IbPaginationComponent,
  IbShortcutRegistryService,
  IbTagComponent,
  type IbTagTone,
} from '@intelibill/ui';
import {
  LucideArrowRight,
  LucideDynamicIcon,
  LucideRefreshCw,
} from '@lucide/angular';

import { ShopPermissionsService } from '../../../../core/layout/shop-permissions.service';
import { PageSkeletonComponent } from '../../../../shared/components/page-skeleton/page-skeleton.component';
import type { DashboardAlertDto, DashboardDto } from '../../services/dashboard.models';
import { DashboardService } from '../../services/dashboard.service';
import { DashboardChartComponent } from './components/dashboard-chart.component';
import { DashboardKpiCardsComponent } from './components/dashboard-kpi-cards.component';
import { OfflineSalesQueueSyncService } from '../../../sales/services/offline-sales-queue-sync.service';
import {
  DASHBOARD_QUICK_ACTIONS,
  type DashboardDisplayAlert,
  type DashboardPeriod,
  type TranslatableText,
  dashboardRangeBound,
  dashboardRangeTooLong,
  formatDateOnly,
  formatOfflineQueueSummary,
  parseDateOnly,
} from './dashboard-page.util';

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
    IbPaginationComponent,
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
  readonly selectedPeriod = signal<DashboardPeriod>('last7');
  customFrom: Date | null = null;
  customTo: Date | null = null;
  customFromIso = '';
  customToIso = '';

  get customFromMin(): string | null {
    return dashboardRangeBound(this.customToIso, -89);
  }

  get customToMax(): string | null {
    return dashboardRangeBound(this.customFromIso, 89);
  }

  get customRangeTooLong(): boolean {
    return dashboardRangeTooLong(this.customFromIso, this.customToIso);
  }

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

  readonly alertsPageSize = 5;
  readonly alertsPage = signal(1);
  readonly alertsTotalPages = computed(() =>
    Math.max(1, Math.ceil(this.displayAlerts().length / this.alertsPageSize)),
  );
  readonly currentAlertsPage = computed(() => Math.min(this.alertsPage(), this.alertsTotalPages()));
  readonly pagedAlerts = computed(() => {
    const start = (this.currentAlertsPage() - 1) * this.alertsPageSize;
    return this.displayAlerts().slice(start, start + this.alertsPageSize);
  });
  readonly alertsPaginationSummary = computed(() => {
    const total = this.displayAlerts().length;
    if (total === 0) return '';
    const start = (this.currentAlertsPage() - 1) * this.alertsPageSize + 1;
    const end = Math.min(total, start + this.alertsPageSize - 1);
    return `${start}–${end} / ${total}`;
  });

  readonly quickActions = DASHBOARD_QUICK_ACTIONS;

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

  onAlertsPageChange(page: number): void {
    this.alertsPage.set(Math.min(Math.max(1, page), this.alertsTotalPages()));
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
    if (this.selectedPeriod() === 'custom' &&
      (!this.customFrom || !this.customTo || this.customFrom > this.customTo ||
        dashboardRangeTooLong(this.customFromIso, this.customToIso))) {
      return;
    }
    this.isLoading.set(true);
    this.errorMessage.set('');
    this.alertsPage.set(1);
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
