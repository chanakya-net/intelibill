/* eslint-disable max-lines -- Splitting the suite changes Vitest module isolation and test execution order. */
import '@angular/compiler';

import { CurrencyPipe } from '@angular/common';
import { signal } from '@angular/core';
import type { ComponentFixture } from '@angular/core/testing';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { of, Subject, throwError } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { AuthService } from '../../../../core/auth/auth.service';
import type { DashboardDto } from '../../services/dashboard.models';
import { DashboardService } from '../../services/dashboard.service';
import { DashboardPageComponent } from './dashboard-page.component';
import { OfflineSalesQueueSyncService } from '../../../sales/services/offline-sales-queue-sync.service';

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
describe('DashboardPageComponent', () => {
  const createSession = (role: 'Owner' | 'Manager' | 'Staff') =>
    ({
      activeShopId: 'shop-1',
      shops: [{ shopId: 'shop-1', shopName: 'Main', role, isDefault: true, lastUsedAt: null }],
    }) as never;

  const createDashboard = (overrides: Partial<DashboardDto> = {}): DashboardDto => ({
    generatedAt: '2026-06-09T10:30:00Z',
    startDate: '2026-06-01',
    endDate: '2026-06-09',
    salesCount: 0,
    salesRevenue: 0,
    hasNoSalesActivity: true,
    customerCreditDue: 0,
    netSalesBooked: 0,
    netProfit: 0,
    netProfitChangePercent: null,
    netExpense: 0,
    supplierPayables: 0,
    alerts: [],
    salesTrendSeries: [],
    latestSales: [],
    lowStockItemCount: 0,
    stockValue: null,
    ...overrides,
  });

  const sessionSignal = signal(createSession('Owner'));

  const authService = {
    session: sessionSignal,
  };

  const dashboardService = {
    getDashboard: vi.fn(),
  };

  const offlineQueueCountsSignal = signal({
    pending: 0,
    syncing: 0,
    failed: 0,
    warning: 0,
    needsReview: 0,
    totalVisible: 0,
  });

  const offlineSalesQueueSync = {
    visibleCounts: offlineQueueCountsSignal,
    refreshActiveStatusCounts: vi.fn<OfflineSalesQueueSyncService['refreshActiveStatusCounts']>(async () =>
      offlineQueueCountsSignal(),
    ),
  };

  const router = {
    navigateByUrl: vi.fn<Router['navigateByUrl']>().mockResolvedValue(true),
  };

  let fixture: ComponentFixture<DashboardPageComponent>;

  beforeEach(() => {
    TestBed.resetTestingModule();
    dashboardService.getDashboard.mockReset();
    router.navigateByUrl.mockClear();
    sessionSignal.set(createSession('Owner'));
    offlineQueueCountsSignal.set({
      pending: 0,
      syncing: 0,
      failed: 0,
      warning: 0,
      needsReview: 0,
      totalVisible: 0,
    });
    offlineSalesQueueSync.refreshActiveStatusCounts.mockClear();

    TestBed.configureTestingModule({
      imports: [
        DashboardPageComponent,
        TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true }),
      ],
      providers: [
        { provide: AuthService, useValue: authService },
        { provide: DashboardService, useValue: dashboardService },
        { provide: Router, useValue: router },
        { provide: OfflineSalesQueueSyncService, useValue: offlineSalesQueueSync },
      ],
    });
  });

  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('loads the last seven days by default', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard()));
    fixture = TestBed.createComponent(DashboardPageComponent);
    const query = dashboardService.getDashboard.mock.calls[0][0];
    const days = (Date.parse(query.to) - Date.parse(query.from)) / 86_400_000;
    expect(fixture.componentInstance.selectedPeriod()).toBe('last7');
    expect(days).toBe(6);
  });

  it('allows 90 inclusive days but never requests a longer custom range', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard()));
    fixture = TestBed.createComponent(DashboardPageComponent);
    const component = fixture.componentInstance;
    component.setPeriod('custom');
    component.onCustomFromInput('2026-01-01');
    component.onCustomToInput('2026-03-31');
    expect(dashboardService.getDashboard).toHaveBeenLastCalledWith({ from: '2026-01-01', to: '2026-03-31' });
    dashboardService.getDashboard.mockClear();
    component.onCustomToInput('2026-04-01');
    component.refreshDashboard();
    expect(dashboardService.getDashboard).not.toHaveBeenCalled();
    expect(component.customRangeTooLong).toBe(true);
    expect(component.customToMax).toBe('2026-03-31');
    component.setPeriod('last7');
    dashboardService.getDashboard.mockClear();
    component.setPeriod('custom');
    expect(dashboardService.getDashboard).not.toHaveBeenCalled();
  });

  it.each(['Owner', 'Manager'] as const)('loads dashboard data for %s roles', (role) => {
    sessionSignal.set(createSession(role));
    dashboardService.getDashboard.mockReturnValue(
      of(
        createDashboard({
          salesCount: 42,
          salesRevenue: 15000,
          hasNoSalesActivity: false,
          netSalesBooked: 14000,
          netExpense: 1000,
          supplierPayables: 2750,
        }),
      ),
    );

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    expect(dashboardService.getDashboard).toHaveBeenCalledWith(
      expect.objectContaining({ from: expect.any(String), to: expect.any(String) }),
    );
    expect(router.navigateByUrl).not.toHaveBeenCalled();
    expect(fixture.componentInstance.dashboard()?.salesCount).toBe(42);
    expect(fixture.componentInstance.isLoading()).toBe(false);
  });

  it('renders sales revenue KPI from dashboard data', () => {
    const dashboard = createDashboard({ salesCount: 15, salesRevenue: 7500, hasNoSalesActivity: false });
    const expectedSalesRevenue = new CurrencyPipe('en-US').transform(
      dashboard.salesRevenue,
      'INR',
      'symbol',
      '1.0-0',
    );
    dashboardService.getDashboard.mockReturnValue(of(dashboard));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const valueEl = fixture.nativeElement.querySelector('[data-testid="sales-revenue-value"]');
    expect(valueEl?.textContent?.trim()).toBe(expectedSalesRevenue);
  });

  it('renders invoice count KPI from dashboard data', () => {
    dashboardService.getDashboard.mockReturnValue(
      of(createDashboard({ salesCount: 15, salesRevenue: 7500, hasNoSalesActivity: false })),
    );

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const valueEl = fixture.nativeElement.querySelector('[data-testid="invoice-count-value"]');
    expect(valueEl?.textContent?.trim()).toContain('15');
  });

  it('renders net profit KPI from dashboard data', () => {
    dashboardService.getDashboard.mockReturnValue(
      of(createDashboard({ netProfit: 2500, hasNoSalesActivity: false })),
    );

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const valueEl = fixture.nativeElement.querySelector('[data-testid="net-profit-value"]');
    expect(valueEl?.textContent?.trim()).toContain('₹');
    expect(valueEl?.textContent?.trim()).toContain('2,500');
  });

  it('renders expenses KPI card with formatted value when dashboard loaded', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard({ salesCount: 5, netExpense: 1250.75 })));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const kpiValue = fixture.nativeElement.querySelector('[data-testid="expenses-kpi-value"]');
    expect(kpiValue).not.toBeNull();
    expect(kpiValue.textContent).toContain('₹');
  });

  it('renders expenses KPI as ₹0 when netExpense is zero', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard({ netExpense: 0 })));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const kpiValue = fixture.nativeElement.querySelector('[data-testid="expenses-kpi-value"]');
    expect(kpiValue?.textContent).toContain('₹0');
  });

  it('renders supplier payables KPI card with formatted value when dashboard loaded', () => {
    dashboardService.getDashboard.mockReturnValue(
      of(createDashboard({ salesCount: 5, hasNoSalesActivity: false, supplierPayables: 2750.5 })),
    );

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const kpiValue = fixture.nativeElement.querySelector('[data-testid="supplier-payables-kpi-value"]');
    expect(kpiValue).not.toBeNull();
    expect(kpiValue.textContent).toContain('₹');
  });

  it('renders supplier payables KPI as ₹0 when supplierPayables is zero', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard({ supplierPayables: 0 })));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const kpiValue = fixture.nativeElement.querySelector('[data-testid="supplier-payables-kpi-value"]');
    expect(kpiValue?.textContent).toContain('₹0');
  });

  it('renders the empty recent activity state', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard()));

    const fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.textContent).toContain('dashboard.latestSales.title');
    expect(host.textContent).toContain('dashboard.latestSales.emptyTitle');
    expect(host.textContent).toContain('dashboard.latestSales.emptyDescription');
  });

  it('renders the loading state while dashboard data is pending', () => {
    const dashboard$ = new Subject<DashboardDto>();
    dashboardService.getDashboard.mockReturnValue(dashboard$.asObservable());

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    const loadingEl = host.querySelector('.dashboard-page__loading');

    expect(fixture.componentInstance.isLoading()).toBe(true);
    expect(loadingEl).not.toBeNull();
    expect(loadingEl?.getAttribute('aria-busy')).toBe('true');
    expect(loadingEl?.querySelector('.ib-skeleton')).toBeTruthy();
  });

  it('renders localized dashboard load errors', () => {
    dashboardService.getDashboard.mockReturnValue(throwError(() => new Error('boom')));

    const fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.textContent).toContain('dashboard.errors.loadFailed');
  });

  it('renders the customer credit due KPI for zero balance', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard({ customerCreditDue: 0 })));

    const fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    const valueEl = host.querySelector('[data-testid="customer-credit-due-value"]');
    expect(valueEl?.textContent).toContain('₹0');
  });

  it('renders the customer credit due KPI for nonzero balance', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard({ customerCreditDue: 1250 })));

    const fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    const valueEl = host.querySelector('[data-testid="customer-credit-due-value"]');
    expect(valueEl?.textContent).toContain('1,250');
  });

  it('renders populated recent activity entries', () => {
    dashboardService.getDashboard.mockReturnValue(
      of(
        createDashboard({
          salesCount: 12,
          hasNoSalesActivity: false,
          latestSales: [
            {
              saleId: 'sale-1',
              invoiceNumber: 'INV-000123',
              customerDisplayName: 'Walk-in Customer',
              soldAt: '2026-06-09T10:00:00Z',
              totalAmount: 1250,
            },
            {
              saleId: 'sale-2',
              invoiceNumber: 'INV-000122',
              customerDisplayName: 'Asha',
              soldAt: '2026-06-09T09:15:00Z',
              totalAmount: 980,
            },
          ],
        }),
      ),
    );

    const fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.textContent).toContain('INV-000123');
    expect(host.textContent).toContain('Walk-in Customer');
    expect(host.textContent).toContain('₹1,250');
    expect(host.textContent).toContain('Asha');
  });

  it('renders pending purchase order alerts with action button', () => {
    dashboardService.getDashboard.mockReturnValue(
      of(
        createDashboard({
          alerts: [
            {
              alertType: 'PendingPurchaseOrder',
              priority: 0,
              title: 'Pending purchase order',
              message: 'PO-1001 from Acme Traders has been partially received.',
              actionLabel: 'Review purchase orders',
              actionRoute: '/inventory/purchase-orders',
            },
          ],
        }),
      ),
    );

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.textContent).toContain('dashboard.alerts.needsAttention');
    expect(host.textContent).toContain('PO-1001 from Acme Traders has been partially received.');
    expect(host.textContent).toContain('dashboard.alerts.view');

    const actionButton = host.querySelector('[data-testid="dashboard-alert-row"] .alerts-list__action') as HTMLButtonElement | null;
    expect(actionButton).toBeTruthy();
    actionButton?.click();
    expect(router.navigateByUrl).toHaveBeenCalledWith('/inventory/purchase-orders');
  });

  it('renders low stock alerts with action button', () => {
    dashboardService.getDashboard.mockReturnValue(
      of(
        createDashboard({
          alerts: [
            {
              alertType: 'LowStock',
              priority: 2,
              title: 'Low stock',
              message: 'Almonds is running low (1 remaining, reorder at 10).',
              actionLabel: 'Manage inventory',
              actionRoute: '/inventory',
            },
          ],
        }),
      ),
    );

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.textContent).toContain('dashboard.alerts.needsAttention');
    expect(host.textContent).toContain('Almonds is running low (1 remaining, reorder at 10).');
    const actionButton = host.querySelector('[data-testid="low-stock-alert-row"] .alerts-list__action') as HTMLButtonElement | null;
    expect(actionButton).toBeTruthy();
    actionButton?.click();
    expect(router.navigateByUrl).toHaveBeenCalledWith('/inventory');
  });

  it('renders expiring batch alerts with action button', () => {
    dashboardService.getDashboard.mockReturnValue(
      of(
        createDashboard({
          alerts: [
            {
              alertType: 'ExpiringBatch',
              priority: 1,
              title: 'Expiring batch',
              message: 'Rice batch B-002 expires on 12 Jun 2026.',
              actionLabel: 'Review batches',
              actionRoute: '/inventory/batches',
            },
          ],
        }),
      ),
    );

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.textContent).toContain('dashboard.alerts.needsAttention');
    expect(host.textContent).toContain('Expiring batch');
    expect(host.textContent).toContain('Rice batch B-002 expires on 12 Jun 2026.');
    const actionButton = host.querySelector('[data-testid="dashboard-alert-row"] .alerts-list__action') as HTMLButtonElement | null;
    expect(actionButton).toBeTruthy();
    actionButton?.click();
    expect(router.navigateByUrl).toHaveBeenCalledWith('/inventory/batches');
  });

  it.each([
    ['pending', { pending: 2, syncing: 0, failed: 0, warning: 0, needsReview: 0, totalVisible: 2 }],
    ['failed', { pending: 0, syncing: 0, failed: 1, warning: 0, needsReview: 0, totalVisible: 1 }],
    ['warning', { pending: 0, syncing: 0, failed: 0, warning: 3, needsReview: 0, totalVisible: 3 }],
    ['needs-review', { pending: 0, syncing: 0, failed: 0, warning: 0, needsReview: 4, totalVisible: 4 }],
  ] as const)('renders offline queue alert for %s counts', (_, counts) => {
    offlineQueueCountsSignal.set(counts);
    dashboardService.getDashboard.mockReturnValue(of(createDashboard()));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.textContent).toContain('dashboard.offlineQueue.title');

    const actionButton = host.querySelector('[data-testid="offline-queue-alert-row"] .alerts-list__action') as HTMLButtonElement | null;
    expect(actionButton).toBeTruthy();
    actionButton?.click();
    expect(router.navigateByUrl).toHaveBeenCalledWith('/sales');
  });

  it('renders badge count with actionable count only, excluding syncing, in mixed state', () => {
    offlineQueueCountsSignal.set({
      pending: 1,
      syncing: 2,
      failed: 0,
      warning: 0,
      needsReview: 0,
      totalVisible: 3,
    });
    dashboardService.getDashboard.mockReturnValue(of(createDashboard()));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.textContent).toContain('dashboard.offlineQueue.title');
    expect(host.textContent).toContain('1 pending');
  });

  it('does not render the offline queue alert for syncing-only counts', () => {
    offlineQueueCountsSignal.set({
      pending: 0,
      syncing: 3,
      failed: 0,
      warning: 0,
      needsReview: 0,
      totalVisible: 3,
    });
    dashboardService.getDashboard.mockReturnValue(of(createDashboard()));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelectorAll('[data-testid="offline-queue-alert-row"]').length).toBe(0);
    expect(host.textContent).not.toContain('dashboard.offlineQueue.title');
  });

  it('does not render the offline queue alert when counts are zero', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard()));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelectorAll('[data-testid="offline-queue-alert-row"]').length).toBe(0);
  });

  it('does not render low stock panel when no low stock alerts', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard({ alerts: [] })));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    const rows = host.querySelectorAll('[data-testid="low-stock-alert-row"]');
    expect(rows.length).toBe(0);
  });

  it('filters low stock alerts independently from purchase order alerts', () => {
    dashboardService.getDashboard.mockReturnValue(
      of(
        createDashboard({
          alerts: [
            {
              alertType: 'PendingPurchaseOrder',
              priority: 1,
              title: 'Pending purchase order',
              message: 'PO-1001 is waiting.',
              actionLabel: 'Review purchase orders',
              actionRoute: '/inventory/purchase-orders',
            },
            {
              alertType: 'LowStock',
              priority: 2,
              title: 'Low stock',
              message: 'Rice is running low (2 remaining, reorder at 10).',
              actionLabel: 'Manage inventory',
              actionRoute: '/inventory',
            },
          ],
        }),
      ),
    );

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    expect(fixture.componentInstance.pendingPurchaseOrderAlerts().length).toBe(1);
    expect(fixture.componentInstance.lowStockAlerts().length).toBe(1);
    expect(fixture.componentInstance.lowStockAlerts()[0].alertType).toBe('LowStock');
  });

  it('filters expiring batch alerts independently from other alerts', () => {
    dashboardService.getDashboard.mockReturnValue(
      of(
        createDashboard({
          alerts: [
            {
              alertType: 'PendingPurchaseOrder',
              priority: 1,
              title: 'Pending purchase order',
              message: 'PO-1001 is waiting.',
              actionLabel: 'Review purchase orders',
              actionRoute: '/inventory/purchase-orders',
            },
            {
              alertType: 'ExpiringBatch',
              priority: 1,
              title: 'Expiring batch',
              message: 'Rice batch B-002 expires on 12 Jun 2026.',
              actionLabel: 'Review batches',
              actionRoute: '/inventory/batches',
            },
            {
              alertType: 'LowStock',
              priority: 2,
              title: 'Low stock',
              message: 'Rice is running low (2 remaining, reorder at 10).',
              actionLabel: 'Manage inventory',
              actionRoute: '/inventory',
            },
          ],
        }),
      ),
    );

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    expect(fixture.componentInstance.pendingPurchaseOrderAlerts().length).toBe(1);
    expect(fixture.componentInstance.expiringBatchAlerts().length).toBe(1);
    expect(fixture.componentInstance.lowStockAlerts().length).toBe(1);
    expect(fixture.componentInstance.expiringBatchAlerts()[0].alertType).toBe('ExpiringBatch');
  });

  it('renders dashboard quick actions with labels and icons', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard()));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const actions = [
      { testId: 'dashboard-quick-action-sales-new', label: 'dashboard.quickActions.newSale' },
      { testId: 'dashboard-quick-action-inventory-batch', label: 'dashboard.quickActions.addInventory' },
      { testId: 'dashboard-quick-action-expenses', label: 'dashboard.quickActions.expenses' },
      { testId: 'dashboard-quick-action-purchase-orders', label: 'dashboard.quickActions.purchaseOrders' },
      { testId: 'dashboard-quick-action-profit-loss', label: 'dashboard.quickActions.profitLoss' },
    ] as const;

    for (const action of actions) {
      const button = fixture.nativeElement.querySelector(`[data-testid="${action.testId}"]`) as HTMLButtonElement | null;
      expect(button).toBeTruthy();
      expect(button?.textContent).toContain(action.label);
      expect(button?.querySelector('svg')).toBeTruthy();
    }
  });

  it('navigates to the configured route when a quick action is clicked', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard()));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const actions = [
      { testId: 'dashboard-quick-action-sales-new', route: '/sales/new' },
      { testId: 'dashboard-quick-action-inventory-batch', route: '/inventory/batch' },
      { testId: 'dashboard-quick-action-expenses', route: '/expenses' },
      { testId: 'dashboard-quick-action-purchase-orders', route: '/inventory/purchase-orders' },
      { testId: 'dashboard-quick-action-profit-loss', route: '/sales/profit-loss' },
    ] as const;

    for (const action of actions) {
      const button = fixture.nativeElement.querySelector(`[data-testid="${action.testId}"]`) as HTMLButtonElement | null;
      expect(button).toBeTruthy();
      button?.click();
      expect(router.navigateByUrl).toHaveBeenCalledWith(action.route);
    }
  });

  it('renders stock value KPI card with formatted currency', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard({ stockValue: 24750.5 })));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const kpiCard: HTMLElement = fixture.nativeElement.querySelector('[data-testid="stock-value-kpi"]');
    expect(kpiCard).not.toBeNull();
    const kpiValue = kpiCard.querySelector('.kpi-value')?.textContent ?? '';
    expect(kpiValue).toContain('24,751');
  });

  it('formats stock value null as zero currency', () => {
    dashboardService.getDashboard.mockReturnValue(of(createDashboard({ stockValue: null })));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const kpiValue = fixture.nativeElement.querySelector('[data-testid="stock-value-kpi"] .kpi-value');
    expect(kpiValue?.textContent).toContain('₹0');
  });

  it('paginates alerts at 5 items per page and navigates across pages', () => {
    const alerts = Array.from({ length: 7 }, (_, index) => ({
      alertType: 'LowStock' as const,
      priority: index,
      title: 'Low stock',
      message: `Item ${index + 1} is running low.`,
      actionLabel: 'Manage inventory',
      actionRoute: '/inventory',
    }));
    dashboardService.getDashboard.mockReturnValue(of(createDashboard({ alerts })));

    fixture = TestBed.createComponent(DashboardPageComponent);
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelectorAll('.alerts-list__item')).toHaveLength(5);
    expect(host.querySelector('ib-pagination')).toBeTruthy();
    expect(host.textContent).toContain('Item 1 is running low.');
    expect(host.textContent).not.toContain('Item 6 is running low.');

    fixture.componentInstance.onAlertsPageChange(2);
    fixture.detectChanges();

    expect(host.querySelectorAll('.alerts-list__item')).toHaveLength(2);
    expect(host.textContent).toContain('Item 6 is running low.');
    expect(host.textContent).toContain('Item 7 is running low.');
  });
});
