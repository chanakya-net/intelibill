import '@angular/compiler';

import { TestBed } from '@angular/core/testing';
import { IbThemeService } from '@intelibill/ui';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { Chart } from 'chart.js';

import { DashboardChartComponent } from './dashboard-chart.component';
import type { DashboardDto } from '../../../services/dashboard.models';

const charts = vi.hoisted(() => new Map<HTMLCanvasElement, unknown>());

vi.mock('chart.js', async (importOriginal) => {
  const original = await importOriginal<typeof import('chart.js')>();
  class MockChart {
    static register = vi.fn();
    static getChart = (canvas: HTMLCanvasElement) => charts.get(canvas);
    data: unknown;
    options: unknown;
    update = vi.fn();
    destroy = vi.fn();

    constructor(context: { canvas: HTMLCanvasElement }, config: { data: unknown; options: unknown }) {
      this.data = config.data;
      this.options = config.options;
      charts.set(context.canvas, this);
    }
  }
  return { ...original, Chart: MockChart };
});

const stubDashboard: DashboardDto = {
  generatedAt: '2026-06-09T10:30:00Z',
  startDate: '2026-06-01',
  endDate: '2026-06-09',
  salesCount: 0,
  salesRevenue: 0,
  hasNoSalesActivity: true,
  customerCreditDue: 0,
  salesBooked: 0,
  netSalesBooked: 0,
  wastageCost: 0,
  cashCollected: 0,
  profitBeforeTax: 0,
  profitAfterTax: 0,
  netProfit: 0,
  netProfitChangePercent: null,
  expenseRecorded: 0,
  expenseCorrection: 0,
  netExpense: 0,
  supplierPayables: 0,
  creditSalesAmount: 0,
  creditSalesPercentage: 0,
  paymentMix: null,
  creditNoteSettlementAmount: 0,
  creditShareWarning: false,
  runningLowStockCount: 0,
  lowStockItemCount: 0,
  criticalStockCount: 0,
  rankedShortageList: [],
  highestDueCustomer: null,
  topFiveDueCustomers: [],
  alerts: [],
  salesTrendSeries: [],
  revenueVsExpenses: [],
  profitTrendSeries: [],
  paymentMixTrendSeries: [],
  previousPeriodSummary: null,
  latestSales: [],
  stockValue: null,
};

describe('DashboardChartComponent', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [DashboardChartComponent, TranslocoTestingModule.forRoot({ langs: {}, preloadLangs: true })],
    });
  });

  it('maps sales trend DTOs into chart labels and datasets', () => {
    const fixture = TestBed.createComponent(DashboardChartComponent);
    fixture.componentRef.setInput('dashboard', {
      ...stubDashboard,
      salesTrendSeries: [
        { date: '2026-06-01', amount: 1200, netAmount: 1100 },
        { date: '2026-06-02', amount: 1800, netAmount: 1650 },
      ],
    });

    expect(fixture.componentInstance.salesTrendChartData()).toEqual({
      labels: ['1 Jun', '2 Jun'],
      datasets: [expect.objectContaining({ label: 'en.dashboard.charts.grossSales', data: [1200, 1800] })],
    });
  });

  it('maps revenue vs expenses DTOs into chart labels and datasets', () => {
    const fixture = TestBed.createComponent(DashboardChartComponent);
    fixture.componentRef.setInput('dashboard', {
      ...stubDashboard,
      revenueVsExpenses: [
        { date: '2026-06-01', revenue: 2400, expenses: 900 },
        { date: '2026-06-02', revenue: 3200, expenses: 1250 },
      ],
    });

    expect(fixture.componentInstance.revenueVsExpensesChartData()).toEqual({
      labels: ['1 Jun', '2 Jun'],
      datasets: [
        expect.objectContaining({ label: 'en.dashboard.charts.revenue', data: [2400, 3200] }),
        expect.objectContaining({ label: 'en.dashboard.charts.expenses', data: [900, 1250] }),
      ],
    });
  });

  it('exposes empty chart datasets when the dashboard series are empty', () => {
    const fixture = TestBed.createComponent(DashboardChartComponent);
    fixture.componentRef.setInput('dashboard', {
      ...stubDashboard,
      salesTrendSeries: [],
      revenueVsExpenses: [],
    });

    expect(fixture.componentInstance.salesTrendChartData()).toEqual({
      labels: [],
      datasets: [expect.objectContaining({ label: 'en.dashboard.charts.grossSales', data: [] })],
    });
    expect(fixture.componentInstance.revenueVsExpensesChartData()).toEqual({
      labels: [],
      datasets: [
        expect.objectContaining({ label: 'en.dashboard.charts.revenue', data: [] }),
        expect.objectContaining({ label: 'en.dashboard.charts.expenses', data: [] }),
      ],
    });
  });

  it('formats sales trend ticks in rupees', () => {
    const fixture = TestBed.createComponent(DashboardChartComponent);

    const tickFormatter = fixture.componentInstance.salesTrendChartOptions.scales?.['y']?.ticks
      ?.callback as ((this: unknown, value: string | number, index: number, ticks: unknown[]) => string) | undefined;
    expect(tickFormatter?.call(undefined, 1250, 0, [])).toBe('₹1,250');
  });

  it('formats revenue vs expenses ticks in rupees', () => {
    const fixture = TestBed.createComponent(DashboardChartComponent);

    const tickFormatter = fixture.componentInstance.revenueVsExpensesChartOptions.scales?.['y']?.ticks
      ?.callback as ((this: unknown, value: string | number, index: number, ticks: unknown[]) => string) | undefined;
    expect(tickFormatter?.call(undefined, 1250, 0, [])).toBe('₹1,250');
  });

  it('updates both mounted charts for palette and resolved mode changes', () => {
    vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockImplementation(function (this: HTMLCanvasElement) {
      return { canvas: this } as CanvasRenderingContext2D;
    });
    const fixture = TestBed.createComponent(DashboardChartComponent);
    const theme = TestBed.inject(IbThemeService);
    theme.setPreference('light');
    theme.setPalette('ib-default');
    fixture.componentRef.setInput('dashboard', stubDashboard);
    fixture.detectChanges();

    const canvases = fixture.nativeElement.querySelectorAll('canvas') as NodeListOf<HTMLCanvasElement>;
    const sales = Chart.getChart(canvases[0]);
    const comparison = Chart.getChart(canvases[1]);
    expect(sales).toBeDefined();
    expect(comparison).toBeDefined();
    const before = sales!.data.datasets[0].borderColor;
    expect(before).toBe('#c2410c');

    document.documentElement.style.setProperty('--ib-primary', '#2452b5');
    document.documentElement.style.setProperty('--ib-ink', '#162748');
    document.documentElement.style.setProperty('--ib-surface', '#ffffff');
    theme.setPalette('cobalt');
    fixture.detectChanges();
    expect(Chart.getChart(canvases[0])).toBe(sales);
    expect(sales!.data.datasets[0].borderColor).toBe('#2452b5');
    expect(sales!.data.datasets[0].borderColor).not.toBe(before);
    expect(comparison!.data.datasets[0].borderColor).toBe('#2452b5');
    expect(comparison!.data.datasets[1].borderColor).not.toBe('#2452b5');
    expect(sales!.options.scales?.['x']?.ticks?.color).toBe('#162748');
    expect(comparison!.options.plugins?.tooltip?.titleColor).toBe('#162748');
    expect(comparison!.options.scales?.['y']?.grid?.color).toBe('#16274826');
    expect(sales!.update).toHaveBeenCalledWith('none');
    expect(comparison!.update).toHaveBeenCalledWith('none');

    document.documentElement.style.setProperty('--ib-primary', '#93b4ff');
    document.documentElement.style.setProperty('--ib-ink', '#ecf1ff');
    document.documentElement.style.setProperty('--ib-surface', '#182239');
    theme.setPreference('dark');
    fixture.detectChanges();
    expect(sales!.data.datasets[0].borderColor).toBe('#93b4ff');
    expect(comparison!.options.scales?.['y']?.ticks?.color).toBe('#ecf1ff');
    expect(comparison!.options.plugins?.tooltip?.backgroundColor).toBe('#182239');
    fixture.destroy();
    document.documentElement.removeAttribute('style');
    vi.restoreAllMocks();
    charts.clear();
  });

});
