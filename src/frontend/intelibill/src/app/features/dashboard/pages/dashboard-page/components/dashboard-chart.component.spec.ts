import '@angular/compiler';

import { TestBed } from '@angular/core/testing';
import { IbThemeService } from '@intelibill/ui';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { Chart } from 'chart.js';

import { DashboardChartComponent } from './dashboard-chart.component';
import type { DashboardDto } from '../../../services/dashboard.models';
import { requiredValue } from '../../../../../../../tests/helpers/required-value';

function createStubCanvasContext(canvas: HTMLCanvasElement): CanvasRenderingContext2D {
  const base: Record<string, unknown> = {
    canvas,
    measureText: () => ({
      width: 24,
      actualBoundingBoxAscent: 8,
      actualBoundingBoxDescent: 2,
      actualBoundingBoxLeft: 0,
      actualBoundingBoxRight: 24,
    }),
    getTransform: () => ({ a: 1, b: 0, c: 0, d: 1, e: 0, f: 0 }),
    createLinearGradient: () => ({ addColorStop: () => {} }),
  };
  return new Proxy(base, {
    get(target, prop) {
      if (typeof prop === 'symbol' || prop === 'length') {
        return undefined;
      }
      if (prop in target) {
        return target[prop];
      }
      return () => {};
    },
  }) as unknown as CanvasRenderingContext2D;
}

const stubDashboard: DashboardDto = {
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
  lowStockItemCount: 0,
  alerts: [],
  salesTrendSeries: [],
  revenueVsExpenses: [],
  latestSales: [],
  stockValue: null,
};

// eslint-disable-next-line max-lines-per-function -- Keep Vitest registration order and the shared suite scope intact.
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

  it('updates both mounted charts and active tooltips for palette and resolved mode changes', () => {
    const origResizeObserver = globalThis.ResizeObserver;
    globalThis.ResizeObserver = class {
      observe(): void {}
      unobserve(): void {}
      disconnect(): void {}
    } as typeof ResizeObserver;
    const contexts = new WeakMap<HTMLCanvasElement, CanvasRenderingContext2D>();
    vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockImplementation(function (this: HTMLCanvasElement) {
      let cached = contexts.get(this);
      if (!cached) {
        cached = createStubCanvasContext(this);
        contexts.set(this, cached);
      }
      return cached;
    });
    const fixture = TestBed.createComponent(DashboardChartComponent);
    const theme = TestBed.inject(IbThemeService);
    try {
      theme.setPreference('light');
      theme.setPalette('ib-default');
      fixture.componentRef.setInput('dashboard', {
        ...stubDashboard,
        salesTrendSeries: [{ date: '2026-06-01', amount: 1200, netAmount: 1100 }],
        revenueVsExpenses: [{ date: '2026-06-01', revenue: 2400, expenses: 900 }],
      });
      fixture.detectChanges();

      const canvases = fixture.nativeElement.querySelectorAll('canvas') as NodeListOf<HTMLCanvasElement>;
      const sales = Chart.getChart(canvases[0]);
      const comparison = Chart.getChart(canvases[1]);
      expect(sales).toBeDefined();
      expect(comparison).toBeDefined();
      const salesUpdateSpy = vi.spyOn(requiredValue(sales), 'update');
      const comparisonUpdateSpy = vi.spyOn(requiredValue(comparison), 'update');
      const before = requiredValue(sales).data.datasets[0].borderColor;
      expect(before).toBe('#c2410c');

      document.documentElement.style.setProperty('--ib-primary', '#504c8c');
      document.documentElement.style.setProperty('--ib-ink', '#27283b');
      document.documentElement.style.setProperty('--ib-surface', '#ffffff');
      theme.setPalette('indigo-ink');
      fixture.detectChanges();
      expect(Chart.getChart(canvases[0])).toBe(sales);
      verifyIndigoCharts(sales, comparison, before);
      expect(salesUpdateSpy).toHaveBeenCalledWith('none');
      expect(comparisonUpdateSpy).toHaveBeenCalledWith('none');

      // Activate a real tooltip under Indigo Ink Light, then switch to Dark and verify cached labelTextColors refresh.
      requiredValue(sales).tooltip?.setActiveElements([{ datasetIndex: 0, index: 0 }], { x: 40, y: 40 });
      requiredValue(sales).update('none');
      expect(requiredValue(sales).tooltip?.labelTextColors).toEqual(['#27283b']);

      document.documentElement.style.setProperty('--ib-primary', 'rgb(183, 177, 237)');
      document.documentElement.style.setProperty('--ib-ink', '#f1f0f9');
      document.documentElement.style.setProperty('--ib-surface', '#242638');
      theme.setPreference('dark');
      fixture.detectChanges();
      expect(requiredValue(sales).data.datasets[0].borderColor).toBe('rgb(183, 177, 237)');
      expect(requiredValue(sales).data.datasets[0].backgroundColor).toBe('rgba(183, 177, 237, 0.88)');
      expect(requiredValue(comparison).data.datasets[1].borderColor).toBe('#5eead4');
      expect(requiredValue(comparison).options.scales?.['y']?.ticks?.color).toBe('rgba(241, 240, 249, 0.78)');
      expect(requiredValue(comparison).options.scales?.['y']?.grid?.color).toBe('rgba(241, 240, 249, 0.12)');
      expect(requiredValue(comparison).options.plugins?.tooltip?.backgroundColor).toBe('#242638');
      expect(requiredValue(comparison).options.plugins?.tooltip?.bodyColor).toBe('#f1f0f9');
      expect(requiredValue(sales).tooltip?.labelTextColors).toEqual(['#f1f0f9']);
    } finally {
      fixture.destroy();
      document.documentElement.removeAttribute('style');
      globalThis.ResizeObserver = origResizeObserver;
      vi.restoreAllMocks();
    }
  });

});

function verifyIndigoCharts(
  sales: ReturnType<typeof Chart.getChart>,
  comparison: ReturnType<typeof Chart.getChart>,
  before: unknown,
): void {
  expect(requiredValue(sales).data.datasets[0].borderColor).toBe('#504c8c');
  expect(requiredValue(sales).data.datasets[0].backgroundColor).toBe('rgba(80, 76, 140, 0.86)');
  expect(requiredValue(sales).data.datasets[0].borderColor).not.toBe(before);
  expect(requiredValue(comparison).data.datasets[0].borderColor).toBe('#504c8c');
  expect(requiredValue(comparison).data.datasets[1].borderColor).toBe('#0d9488');
  expect(requiredValue(comparison).data.datasets[1].backgroundColor).toBe('rgba(13, 148, 136, 0.82)');
  expect(requiredValue(sales).options.scales?.['x']?.ticks?.color).toBe('rgba(39, 40, 59, 0.78)');
  expect(requiredValue(comparison).options.plugins?.tooltip?.titleColor).toBe('#27283b');
  expect(requiredValue(comparison).options.scales?.['y']?.grid?.color).toBe('rgba(39, 40, 59, 0.1)');
}
