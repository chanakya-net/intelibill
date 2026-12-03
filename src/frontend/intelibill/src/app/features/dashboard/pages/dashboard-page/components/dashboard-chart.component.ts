import { DOCUMENT } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  computed,
  effect,
  inject,
  input,
  viewChild,
} from '@angular/core';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { IbCardComponent, IbThemeService } from '@intelibill/ui';
import {
  BarController,
  BarElement,
  CategoryScale,
  Chart,
  type ChartData,
  type ChartOptions,
  Legend,
  LinearScale,
  Tooltip,
} from 'chart.js';

import {
  DashboardDto,
  RevenueVsExpensesPointDto,
  SalesTrendPointDto,
} from '../../../services/dashboard.models';

Chart.register(BarController, BarElement, CategoryScale, LinearScale, Legend, Tooltip);

interface ChartPalette {
  revenueBorder: string;
  revenueFill: string;
  expensesBorder: string;
  expensesFill: string;
  tickColor: string;
  legendColor: string;
  gridColor: string;
  tooltipBg: string;
  tooltipTitle: string;
  tooltipBody: string;
  tooltipBorder: string;
}

const LIGHT_PALETTE: ChartPalette = {
  revenueBorder: '#c2410c',
  revenueFill: 'rgba(194, 65, 12, 0.85)',
  expensesBorder: '#047857',
  expensesFill: 'rgba(4, 120, 87, 0.82)',
  tickColor: '#5c5c66',
  legendColor: '#3f3f46',
  gridColor: 'rgba(24, 24, 27, 0.08)',
  tooltipBg: '#18181b',
  tooltipTitle: '#f7f7f5',
  tooltipBody: '#e4e2dc',
  tooltipBorder: '#3f3f46',
};

const DARK_PALETTE: ChartPalette = {
  revenueBorder: '#e57a54',
  revenueFill: 'rgba(229, 122, 84, 0.88)',
  expensesBorder: '#6ee7b7',
  expensesFill: 'rgba(110, 231, 183, 0.82)',
  tickColor: '#9ca3af',
  legendColor: '#d1d5db',
  gridColor: 'rgba(243, 244, 246, 0.1)',
  tooltipBg: '#1e232b',
  tooltipTitle: '#f3f4f6',
  tooltipBody: '#d1d5db',
  tooltipBorder: '#37404f',
};

function resolveChartPalette(document: Document, isDark: boolean): ChartPalette {
  const fallback = isDark ? DARK_PALETTE : LIGHT_PALETTE;
  const styles = document.defaultView?.getComputedStyle(document.documentElement);
  const primary = styles?.getPropertyValue('--ib-primary').trim() || fallback.revenueBorder;
  const ink = styles?.getPropertyValue('--ib-ink').trim() || fallback.legendColor;
  const surface = styles?.getPropertyValue('--ib-surface').trim() || fallback.tooltipBg;
  const expense = isDark ? DARK_PALETTE.revenueBorder : LIGHT_PALETTE.revenueBorder;

  return {
    revenueBorder: primary,
    revenueFill: primary,
    expensesBorder: expense,
    expensesFill: expense,
    tickColor: ink,
    legendColor: ink,
    gridColor: `${ink}26`,
    tooltipBg: surface,
    tooltipTitle: ink,
    tooltipBody: ink,
    tooltipBorder: primary,
  };
}

const rupeeFormatter = new Intl.NumberFormat('en-IN', {
  style: 'currency',
  currency: 'INR',
  maximumFractionDigits: 0,
});

function formatRupeeTick(value: string | number): string {
  const numericValue = typeof value === 'number' ? value : Number(value);
  return rupeeFormatter.format(Number.isFinite(numericValue) ? numericValue : 0);
}

function formatChartDateLabel(date: string): string {
  const parsed = new Date(`${date}T00:00:00`);
  if (Number.isNaN(parsed.getTime())) {
    return date;
  }

  return parsed.toLocaleDateString('en-IN', { day: 'numeric', month: 'short' });
}

function createCurrencyBarChartOptions(palette: ChartPalette): ChartOptions<'bar'> {
  return {
    responsive: true,
    maintainAspectRatio: false,
    interaction: {
      mode: 'index',
      intersect: false,
    },
    plugins: {
      legend: {
        position: 'bottom',
        labels: {
          usePointStyle: true,
          color: palette.legendColor,
        },
      },
      tooltip: {
        backgroundColor: palette.tooltipBg,
        titleColor: palette.tooltipTitle,
        bodyColor: palette.tooltipBody,
        borderColor: palette.tooltipBorder,
        borderWidth: 1,
        padding: 10,
      },
    },
    scales: {
      x: {
        offset: true,
        grid: {
          display: false,
        },
        ticks: {
          color: palette.tickColor,
          maxRotation: 0,
          autoSkip: true,
          maxTicksLimit: 7,
        },
      },
      y: {
        beginAtZero: true,
        grid: {
          color: palette.gridColor,
        },
        ticks: {
          color: palette.tickColor,
          callback: (value) => formatRupeeTick(value),
        },
      },
    },
  };
}

function mapTrendLabels<T extends { date: string }>(points: readonly T[]): string[] {
  return points.map((point) => formatChartDateLabel(point.date));
}

function buildSalesTrendData(
  points: readonly SalesTrendPointDto[],
  label: string,
  palette: ChartPalette,
): ChartData<'bar', number[], string> {
  return {
    labels: mapTrendLabels(points),
    datasets: [
      {
        label,
        data: points.map((point) => point.amount),
        backgroundColor: palette.revenueFill,
        borderColor: palette.revenueBorder,
        borderWidth: 1,
        borderRadius: 6,
        maxBarThickness: 28,
      },
    ],
  };
}

function buildRevenueVsExpensesData(
  points: readonly RevenueVsExpensesPointDto[],
  labels: { revenue: string; expenses: string },
  palette: ChartPalette,
): ChartData<'bar', number[], string> {
  return {
    labels: mapTrendLabels(points),
    datasets: [
      {
        label: labels.revenue,
        data: points.map((point) => point.revenue),
        backgroundColor: palette.revenueFill,
        borderColor: palette.revenueBorder,
        borderWidth: 1,
        borderRadius: 6,
        maxBarThickness: 22,
      },
      {
        label: labels.expenses,
        data: points.map((point) => point.expenses),
        backgroundColor: palette.expensesFill,
        borderColor: palette.expensesBorder,
        borderWidth: 1,
        borderRadius: 6,
        maxBarThickness: 22,
      },
    ],
  };
}

@Component({
  selector: 'app-dashboard-chart',
  standalone: true,
  imports: [IbCardComponent, TranslocoPipe],
  templateUrl: './dashboard-chart.component.html',
  styleUrl: './dashboard-chart.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardChartComponent {
  private readonly transloco = inject(TranslocoService);
  private readonly theme = inject(IbThemeService);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);

  readonly dashboard = input<DashboardDto | null>(null);

  readonly salesTrendCanvas = viewChild<ElementRef<HTMLCanvasElement>>('salesTrendCanvas');
  readonly revenueVsExpensesCanvas = viewChild<ElementRef<HTMLCanvasElement>>('revenueVsExpensesCanvas');

  private readonly palette = computed<ChartPalette>(() => {
    const isDark = this.theme.isDark();
    return this.theme.palette() === 'ib-default'
      ? (isDark ? DARK_PALETTE : LIGHT_PALETTE)
      : resolveChartPalette(this.document, isDark);
  });

  readonly salesTrendChartOptionsSignal = computed(() => createCurrencyBarChartOptions(this.palette()));
  readonly revenueVsExpensesChartOptionsSignal = computed(() => createCurrencyBarChartOptions(this.palette()));

  readonly salesTrendChartData = computed(() =>
    buildSalesTrendData(
      this.dashboard()?.salesTrendSeries ?? [],
      this.transloco.translate('dashboard.charts.grossSales'),
      this.palette(),
    ),
  );

  readonly revenueVsExpensesChartData = computed(() =>
    buildRevenueVsExpensesData(
      this.dashboard()?.revenueVsExpenses ?? [],
      {
        revenue: this.transloco.translate('dashboard.charts.revenue'),
        expenses: this.transloco.translate('dashboard.charts.expenses'),
      },
      this.palette(),
    ),
  );

  private salesTrendChart: Chart<'bar', number[], string> | null = null;
  private revenueVsExpensesChart: Chart<'bar', number[], string> | null = null;

  constructor() {
    effect(() => {
      const canvas = this.salesTrendCanvas()?.nativeElement;
      const data = this.salesTrendChartData();
      const options = this.salesTrendChartOptionsSignal();
      this.salesTrendChart = this.syncChart(this.salesTrendChart, canvas, data, options);
    });

    effect(() => {
      const canvas = this.revenueVsExpensesCanvas()?.nativeElement;
      const data = this.revenueVsExpensesChartData();
      const options = this.revenueVsExpensesChartOptionsSignal();
      this.revenueVsExpensesChart = this.syncChart(this.revenueVsExpensesChart, canvas, data, options);
    });

    this.destroyRef.onDestroy(() => {
      this.salesTrendChart?.destroy();
      this.revenueVsExpensesChart?.destroy();
      this.salesTrendChart = null;
      this.revenueVsExpensesChart = null;
    });
  }

  get salesTrendChartOptions(): ChartOptions<'bar'> {
    return this.salesTrendChartOptionsSignal();
  }

  get revenueVsExpensesChartOptions(): ChartOptions<'bar'> {
    return this.revenueVsExpensesChartOptionsSignal();
  }

  private syncChart(
    existing: Chart<'bar', number[], string> | null,
    canvas: HTMLCanvasElement | undefined,
    data: ChartData<'bar', number[], string>,
    options: ChartOptions<'bar'>,
  ): Chart<'bar', number[], string> | null {
    if (!canvas) {
      return existing;
    }

    if (existing) {
      existing.data = data;
      existing.options = options;
      existing.update('none');
      return existing;
    }

    try {
      const context = canvas.getContext('2d');
      if (!context) {
        return null;
      }

      return new Chart(context, {
        type: 'bar',
        data,
        options,
      });
    } catch {
      return null;
    }
  }
}
