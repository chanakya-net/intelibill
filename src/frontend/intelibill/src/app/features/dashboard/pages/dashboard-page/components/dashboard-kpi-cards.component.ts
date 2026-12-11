import { CurrencyPipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import type { DashboardDto } from '../../../services/dashboard.models';

@Component({
  selector: 'app-dashboard-kpi-cards',
  standalone: true,
  imports: [CurrencyPipe, DecimalPipe, TranslocoPipe],
  templateUrl: './dashboard-kpi-cards.component.html',
  styleUrl: './dashboard-kpi-cards.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DashboardKpiCardsComponent {
  readonly dashboard = input<DashboardDto | null>(null);

  readonly netProfitChangePercent = computed(() => {
    const dashboard = this.dashboard();
    return dashboard?.grossTradingProfitChangePercent === undefined
      ? (dashboard?.netProfitChangePercent ?? null)
      : dashboard.grossTradingProfitChangePercent;
  });

  readonly hasOperatingProfit = computed(() => {
    const operatingProfit = this.dashboard()?.economics?.operatingProfit;
    return operatingProfit !== null && operatingProfit !== undefined;
  });

  readonly formattedExpenses = computed(() => this.formatCurrency(this.dashboard()?.netExpense ?? 0));
  readonly formattedSupplierPayables = computed(() => this.formatCurrency(this.dashboard()?.supplierPayables ?? 0));
  readonly formattedStockValue = computed(() => this.formatCurrency(this.dashboard()?.stockValue ?? 0));

  private formatCurrency(amount: number): string {
    return new Intl.NumberFormat('en-IN', {
      style: 'currency',
      currency: 'INR',
      maximumFractionDigits: 0,
    }).format(amount);
  }
}
