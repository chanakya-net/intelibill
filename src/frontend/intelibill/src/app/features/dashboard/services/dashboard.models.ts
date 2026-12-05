import type { ProfitLossEconomicsDto } from '../../sales/services/sale.models';

export interface DashboardAlertDto {
  alertType: string;
  priority: number;
  title: string;
  message: string;
  actionLabel: string;
  actionRoute: string;
}

export interface SalesTrendPointDto {
  cancellationAmount?: number;
  date: string;
  amount: number;
  netAmount: number;
}

export interface RevenueVsExpensesPointDto {
  date: string;
  revenue: number;
  expenses: number;
}

export interface LatestSaleDto {
  status?: 'Posted' | 'Cancelled';
  cancellationReference?: string | null;
  cancelledAt?: string | null;
  saleId: string;
  invoiceNumber: string;
  customerDisplayName: string;
  soldAt: string;
  totalAmount: number;
}

export interface DashboardDto {
  cancellationAmount?: number;
  cancellationCount?: number;
  economics?: ProfitLossEconomicsDto | null;
  grossTradingProfitChangePercent?: number | null;
  generatedAt: string;
  startDate: string;
  endDate: string;
  salesCount: number;
  salesRevenue: number | null;
  hasNoSalesActivity: boolean;
  customerCreditDue: number;
  netSalesBooked: number | null;
  netProfit: number | null;
  netProfitChangePercent: number | null;
  netExpense: number | null;
  supplierPayables: number;
  lowStockItemCount: number;
  alerts: DashboardAlertDto[];
  salesTrendSeries: SalesTrendPointDto[] | null;
  revenueVsExpenses?: RevenueVsExpensesPointDto[] | null;
  latestSales: LatestSaleDto[];
  stockValue: number | null;
}

export interface DashboardQueryParams {
  from?: string;
  to?: string;
}
