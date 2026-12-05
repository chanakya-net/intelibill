using Intelibill.Application.Features.Sales.DTOs;

namespace Intelibill.Application.Features.Dashboard.DTOs;

public sealed record DashboardDto(
    DateTimeOffset GeneratedAt,
    DateOnly StartDate,
    DateOnly EndDate,
    int SalesCount,
    decimal? SalesRevenue,
    bool HasNoSalesActivity,
    decimal CustomerCreditDue,
    decimal? NetSalesBooked,
    decimal? NetProfit,
    decimal? NetProfitChangePercent,
    decimal? NetExpense,
    decimal SupplierPayables,
    int LowStockItemCount,
    IReadOnlyList<DashboardAlertDto> Alerts,
    IReadOnlyList<SalesTrendPointDto>? SalesTrendSeries,
    IReadOnlyList<RevenueVsExpensesPointDto>? RevenueVsExpenses,
    IReadOnlyList<DashboardLatestSaleDto> LatestSales,
    decimal? StockValue,
    ProfitLossEconomicsDto? Economics = null,
    decimal? GrossTradingProfitChangePercent = null,
    decimal CancellationAmount = 0m,
    int CancellationCount = 0,
    decimal QuarantinedStockQuantity = 0,
    decimal QuarantinedStockValue = 0);
