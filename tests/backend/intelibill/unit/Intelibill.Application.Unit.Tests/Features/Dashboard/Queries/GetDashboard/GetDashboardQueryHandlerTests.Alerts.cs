using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Dashboard.DTOs;
using Intelibill.Application.Features.Dashboard.Queries.GetDashboard;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Sales.Queries.GetProfitLossReport;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Application.Unit.Tests.Features.Exports.Accounting;
using BusinessTimeZones = Intelibill.Domain.Common.BusinessTimeZones;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using NSubstitute;
using System.Globalization;
using System.Text.Json;

namespace Intelibill.Application.Unit.Tests.Features.Dashboard.Queries.GetDashboard;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed partial class GetDashboardQueryHandlerTests
#pragma warning restore CA1506
{
    [Fact]
    public async Task HandleAsync_WithBatchExpiringToday_ProducesTodayMessage()
    {
        var shopId = Guid.NewGuid();
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, null, null, "Manager");
        var today = BusinessTestDoubles.RealClock().Today(BusinessTimeZones.DefaultId);
        ConfigureExpiringBatchAlerts(
            [
                new ExpiringBatchAlertReadModel(
                    Guid.NewGuid(),
                    "Milk",
                    "B-001",
                    today,
                    4m),
            ]);

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        var alert = Assert.Single(result.Value.Alerts);
        Assert.Equal("ExpiringBatch", alert.AlertType);
        Assert.Equal(0, alert.Priority);
        Assert.Equal("Milk batch B-001 expires today.", alert.Message);
    }

    [Fact]
    public async Task HandleAsync_WithLowStockAlerts_PopulatesAlertsWithLowStockEntries()
    {
        var shopId = Guid.NewGuid();
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, null, null, "Owner");
        var lowStockAlerts = new[]
        {
            new LowStockAlertReadModel(Guid.NewGuid(), "Almonds", 1m, 10m),
            new LowStockAlertReadModel(Guid.NewGuid(), "Biscuits", 3m, 10m),
        };
        ConfigureLowStockAlerts(lowStockAlerts);

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(2, result.Value.Alerts.Count);
        Assert.Equal(
            new DashboardAlertDto(
                "LowStock",
                2,
                "Low stock",
                "Almonds is running low (1 remaining, reorder at 10).",
                "Manage inventory",
                "/inventory"),
            result.Value.Alerts[0]);
        Assert.Equal(
            new DashboardAlertDto(
                "LowStock",
                2,
                "Low stock",
                "Biscuits is running low (3 remaining, reorder at 10).",
                "Manage inventory",
                "/inventory"),
            result.Value.Alerts[1]);
        await _inventoryRepository.Received(1).GetTopLowStockAlertsAsync(shopId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WithBothPendingPOAndLowStockAlerts_AlertsContainsBothTypes()
    {
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, null, "Owner");
        ConfigurePendingPurchaseOrderAlerts([
            new PendingPurchaseOrderAlertReadModel(
                Guid.NewGuid(),
                "PO-1001",
                "Acme",
                PurchaseOrderStatus.Placed,
                DateTimeOffset.UtcNow),
        ]);
        ConfigureLowStockAlerts([
            new LowStockAlertReadModel(Guid.NewGuid(), "Rice", 2m, 10m),
        ]);

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(2, result.Value.Alerts.Count);
        Assert.Equal("PendingPurchaseOrder", result.Value.Alerts[0].AlertType);
        Assert.Equal("LowStock", result.Value.Alerts[1].AlertType);
    }

    [Fact]
    public async Task HandleAsync_LowStockAlertsCallsRepoWithShopId()
    {
        var shopId = Guid.NewGuid();
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, null, null, "Owner");

        await _handler.HandleAsync(query, CancellationToken.None);

        await _inventoryRepository.Received(1).GetTopLowStockAlertsAsync(shopId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WithActiveBatches_PopulatesStockValue()
    {
        ConfigureStockValue(12500.50m);
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, null, "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(12500.50m, result.Value.StockValue);
    }

    [Fact]
    public async Task HandleAsync_WithLowStockItems_PopulatesLowStockItemCount()
    {
        ConfigureLowStockCount(4);
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, null, "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(4, result.Value.LowStockItemCount);
    }

    [Fact]
    public async Task HandleAsync_WithNoActiveBatches_StockValueIsZero()
    {
        ConfigureStockValue(0m);
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, null, "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(0m, result.Value.StockValue);
    }

    [Fact]
    public async Task HandleAsync_StockValueCallsRepoWithShopId()
    {
        var shopId = Guid.NewGuid();
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, null, null, "Owner");

        await _handler.HandleAsync(query, CancellationToken.None);

        await _inventoryBatchRepository.Received(1).GetStockValueAtCostByShopAsync(
            shopId,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_LowStockCountCallsRepoWithShopId()
    {
        var shopId = Guid.NewGuid();
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, null, null, "Owner");

        await _handler.HandleAsync(query, CancellationToken.None);

        await _inventoryRepository.Received(1).CountLowStockItemsByShopAsync(
            shopId,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WithStaffRole_ReturnsForbidden()
    {
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, null, "Staff");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Single(result.Errors);
        Assert.Equal(Errors.Dashboard.UserIsNotOwnerOrManager.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WithOnlyFromDate_ReturnsPartialDateRangeError()
    {
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 5, 1), null, "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Single(result.Errors);
        Assert.Equal(Errors.Dashboard.PartialDateRange.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WithOnlyToDate_ReturnsPartialDateRangeError()
    {
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, new DateOnly(2026, 5, 31), "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Single(result.Errors);
        Assert.Equal(Errors.Dashboard.PartialDateRange.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WithFromGreaterThanTo_ReturnsInvalidDateRangeError()
    {
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 5, 31), new DateOnly(2026, 5, 1), "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Single(result.Errors);
        Assert.Equal(Errors.Dashboard.InvalidDateRange.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WithRangeOver90Days_ReturnsDateRangeTooLargeError()
    {
        var from = new DateOnly(2026, 1, 1);
        var to = from.AddDays(91);
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), from, to, "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Single(result.Errors);
        Assert.Equal(Errors.Dashboard.DateRangeTooLarge.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WithRangeExactly90Days_Succeeds()
    {
        var from = new DateOnly(2026, 1, 1);
        var to = from.AddDays(89);
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), from, to, "Manager");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(from, result.Value.StartDate);
        Assert.Equal(to, result.Value.EndDate);
    }

    [Fact]
    public async Task HandleAsync_WithExpenses_PopulatesNetExpense()
    {
        ConfigureExpenseTrend([
            new ExpenseDailyBucketReadModel(new DateOnly(2026, 5, 1), 300m),
            new ExpenseDailyBucketReadModel(new DateOnly(2026, 5, 3), 50.50m),
        ]);
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, null, "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(350.50m, result.Value.NetExpense);
    }

    [Fact]
    public async Task HandleAsync_WithNoExpenses_NetExpenseIsZero()
    {
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, null, "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(0m, result.Value.NetExpense);
    }

    [Fact]
    public async Task HandleAsync_WithSupplierPayables_PopulatesSupplierPayables()
    {
        ConfigureSupplierPayables(2750.50m);
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, null, "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(2750.50m, result.Value.SupplierPayables);
        await _supplierLedgerEntryRepository.Received(1).GetSupplierPayablesAsync(query.ShopId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_CallsSupplierLedgerRepositoryWithActiveShop()
    {
        var shopId = Guid.NewGuid();
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, null, null, "Manager");

        await _handler.HandleAsync(query, CancellationToken.None);

        await _supplierLedgerEntryRepository.Received(1).GetSupplierPayablesAsync(
            shopId,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_CallsExpenseRepositoryWithAppliedDateRange()
    {
        var from = new DateOnly(2026, 5, 1);
        var to = new DateOnly(2026, 5, 31);
        var shopId = Guid.NewGuid();
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, from, to, "Owner");

        await _handler.HandleAsync(query, CancellationToken.None);

        await _expenseRepository.Received(1).GetDailyExpenseTrendAsync(
            shopId,
            from,
            to,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WithSalesData_PopulatesSalesRevenueAndInvoiceCount()
    {
        var shopId = Guid.NewGuid();
        var from = new DateOnly(2026, 5, 1);
        var to = new DateOnly(2026, 5, 31);
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, from, to, "Owner");

        ConfigureSummary(new SalesHistorySummaryReadModel(PeriodSales: 9500m, InvoiceCount: 42, RefundAmount: 500m));

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(9500m, result.Value.SalesRevenue);
        Assert.Equal(42, result.Value.SalesCount);
        Assert.False(result.Value.HasNoSalesActivity);
    }

    [Fact]
    public async Task Handle_ReturnsOnlyComputedFields()
    {
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, null, "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        var json = JsonSerializer.Serialize(result.Value, CamelCaseJsonOptions);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        foreach (var field in RemovedDashboardFields)
        {
            Assert.False(root.TryGetProperty(field, out _), $"Unexpected constant field '{field}' on DashboardDto.");
        }
    }

    [Fact]
    public async Task HandleAsync_WithNoSales_SalesRevenueIsZeroAndHasNoSalesActivity()
    {
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, null, "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(0m, result.Value.SalesRevenue);
        Assert.Equal(0, result.Value.SalesCount);
        Assert.True(result.Value.HasNoSalesActivity);
    }

    [Fact]
    public async Task HandleAsync_WithSparseSalesTrend_FillsMissingDaysAndOrdersAscending()
    {
        var from = new DateOnly(2026, 5, 1);
        var to = new DateOnly(2026, 5, 3);
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), from, to, "Owner");
        ConfigureSalesTrend(
            [
                new SalesTrendBucketReadModel(new DateOnly(2026, 5, 1), 100m, 0m),
                new SalesTrendBucketReadModel(new DateOnly(2026, 5, 3), 250m, 30m),
            ]);

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(
            new[]
            {
                new SalesTrendPointDto(new DateOnly(2026, 5, 1), 100m, 100m),
                new SalesTrendPointDto(new DateOnly(2026, 5, 2), 0m, 0m),
                new SalesTrendPointDto(new DateOnly(2026, 5, 3), 250m, 220m),
            },
            result.Value.SalesTrendSeries);
    }

    [Fact]
    public async Task HandleAsync_WithSparseRevenueVsExpenses_FillsMissingDaysAndAlignsWithSalesLabels()
    {
        var from = new DateOnly(2026, 5, 1);
        var to = new DateOnly(2026, 5, 3);
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), from, to, "Owner");
        ConfigureSalesTrend(
            [
                new SalesTrendBucketReadModel(new DateOnly(2026, 5, 1), 100m, 10m),
                new SalesTrendBucketReadModel(new DateOnly(2026, 5, 3), 250m, 30m),
            ]);
        ConfigureExpenseTrend(
            [
                new ExpenseDailyBucketReadModel(new DateOnly(2026, 5, 1), 25m),
                new ExpenseDailyBucketReadModel(new DateOnly(2026, 5, 3), 80m),
            ]);

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(
            new[]
            {
                new RevenueVsExpensesPointDto(new DateOnly(2026, 5, 1), 90m, 25m),
                new RevenueVsExpensesPointDto(new DateOnly(2026, 5, 2), 0m, 0m),
                new RevenueVsExpensesPointDto(new DateOnly(2026, 5, 3), 220m, 80m),
            },
            result.Value.RevenueVsExpenses);
        Assert.Equal(
            result.Value.SalesTrendSeries!.Select(point => point.Date),
            result.Value.RevenueVsExpenses!.Select(point => point.Date));
    }

    [Fact]
    public async Task HandleAsync_SalesRevenue_EqualsGrossSalesMinusReturns()
    {
        var shopId = Guid.NewGuid();
        var from = new DateOnly(2026, 6, 1);
        var to = new DateOnly(2026, 6, 30);
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, from, to, "Owner");

        ConfigureSummary(new SalesHistorySummaryReadModel(PeriodSales: 4800m, InvoiceCount: 10, RefundAmount: 200m));

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(4800m, result.Value.SalesRevenue);
        Assert.Equal(10, result.Value.SalesCount);
    }
}
