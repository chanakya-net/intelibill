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

public sealed partial class GetDashboardQueryHandlerTests
{
    private void ConfigureSummary(SalesHistorySummaryReadModel summary)
    {
        _saleRepository.GetHistorySummaryAsync(
                Arg.Any<Guid>(),
                Arg.Any<DateOnly>(),
                Arg.Any<DateOnly>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(summary));
    }

    private void ConfigureLatestSales(IReadOnlyList<DashboardLatestSaleReadModel> latestSales)
    {
        _saleRepository.GetLatestDashboardSalesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(latestSales));
    }

    private void ConfigureExpenseSum(decimal sum)
    {
        _expenseRepository.GetSumByShopAndDateRangeAsync(
                Arg.Any<Guid>(),
                Arg.Any<DateOnly>(),
                Arg.Any<DateOnly>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(sum));
    }

    private void ConfigureExpenseTrend(IReadOnlyList<ExpenseDailyBucketReadModel> trend)
    {
        _expenseRepository.GetDailyExpenseTrendAsync(
                Arg.Any<Guid>(),
                Arg.Any<DateOnly>(),
                Arg.Any<DateOnly>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(trend));
    }

    private void ConfigureStockValue(decimal value)
    {
        _inventoryBatchRepository
            .GetStockValueAtCostByShopAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(value));
    }

    private void ConfigureCustomerCreditDue(decimal customerCreditDue)
    {
        _customerLedgerEntryRepository.GetCustomerCreditDueAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(customerCreditDue));
    }

    private void ConfigurePendingPurchaseOrderAlerts(IReadOnlyList<PendingPurchaseOrderAlertReadModel> alerts)
    {
        _purchaseOrderRepository
            .GetPendingPurchaseOrderAlertsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(alerts));
    }

    private void ConfigureExpiringBatchAlerts(IReadOnlyList<ExpiringBatchAlertReadModel> alerts)
    {
        _inventoryBatchRepository
            .GetExpiringBatchAlertsAsync(Arg.Any<Guid>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(alerts));
    }

    private void ConfigureSupplierPayables(decimal sum)
    {
        _supplierLedgerEntryRepository.GetSupplierPayablesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(sum));
    }

    private void ConfigureLowStockCount(int count)
    {
        _inventoryRepository
            .CountLowStockItemsByShopAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(count));
    }

    private static User MakeUser() =>
        User.CreateWithEmail("sales@test.com", "hash", "Sales", "User");

    private static Shop MakeShop() =>
        Shop.Create("Test Shop", "123 Main St", "City", "State", "560001", null, null, null);

    private static ShopMembership MakeMembership(Guid shopId, Guid userId) =>
        ShopMembership.Create(shopId, userId, ShopRole.Owner, true);

    private void ConfigureEmptyProfitLossData()
    {
        _saleRepository.GetByShopAndDateRangeAsync(Arg.Any<Guid>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<Sale>>(Array.Empty<Sale>()));
        _saleRepository.GetByIdsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<Sale>>(Array.Empty<Sale>()));
        _saleReturnRepository.GetPostedInRangeAsync(Arg.Any<Guid>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SaleReturn>>(Array.Empty<SaleReturn>()));
        _inventoryAdjustmentRepository.GetPostedInRangeAsync(Arg.Any<Guid>(), Arg.Any<UtcDateWindow>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<InventoryAdjustment>>(Array.Empty<InventoryAdjustment>()));
    }

    private void ConfigureSalesTrend(IReadOnlyList<SalesTrendBucketReadModel> trend)
    {
        _saleRepository.GetDailySalesTrendAsync(
                Arg.Any<Guid>(),
                Arg.Any<DateOnly>(),
                Arg.Any<DateOnly>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(trend));
    }

    private void ConfigureLowStockAlerts(IReadOnlyList<LowStockAlertReadModel> alerts)
    {
        _inventoryRepository
            .GetTopLowStockAlertsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(alerts));
    }

    private void ConfigureProfitLossSales(Guid shopId, DateOnly from, DateOnly to, decimal netProfit)
    {
        _saleRepository.GetByShopAndDateRangeAsync(
                shopId,
                from,
                to,
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<Sale>>([CreateProfitSale(shopId, from, netProfit)]));
    }

    private static Sale CreateProfitSale(Guid shopId, DateOnly soldOn, decimal netProfit)
    {
        var saleItem = SaleItem.CreateGoods(
            shopId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Item",
            "BC-001",
            1m,
            0m,
            netProfit,
            netProfit,
            0m,
            false,
            false,
            totalAmount: netProfit);

        return TestSales.Create(
            shopId,
            $"INV-{soldOn:yyyyMMdd}",
            null,
            "Customer",
            null,
            PaymentMethod.Cash,
            new DateTimeOffset(soldOn.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            netProfit,
            0m,
            netProfit,
            0m,
            [saleItem]);
    }

    private static (DateOnly From, DateOnly To) GetPreviousPeriodRange(DateOnly appliedFrom, DateOnly appliedTo)
    {
        var rangeLength = appliedTo.DayNumber - appliedFrom.DayNumber + 1;
        var previousTo = appliedFrom.AddDays(-1);
        var previousFrom = previousTo.AddDays(-(rangeLength - 1));
        return (previousFrom, previousTo);
    }

    private static void AssertSkeletonShape(DashboardDto dto)
    {
        Assert.Equal(0, dto.SalesCount);
        Assert.Equal(0m, dto.SalesRevenue);
        Assert.True(dto.HasNoSalesActivity);
        Assert.Equal(0m, dto.NetSalesBooked);
        Assert.Equal(0m, dto.NetProfit);
        Assert.Null(dto.NetProfitChangePercent);
        Assert.Equal(0m, dto.NetExpense);
        Assert.Equal(0m, dto.SupplierPayables);
        Assert.Equal(0m, dto.CustomerCreditDue);
        Assert.Equal(0, dto.LowStockItemCount);
        Assert.Empty(dto.Alerts);
        Assert.NotNull(dto.SalesTrendSeries);
        AssertSalesTrendSeries(dto);
        Assert.NotNull(dto.RevenueVsExpenses);
        AssertRevenueVsExpensesSeries(dto);
        Assert.NotNull(dto.LatestSales);
        Assert.Empty(dto.LatestSales);
        Assert.Equal(0m, dto.StockValue);
    }

    private static void AssertSalesTrendSeries(DashboardDto dto)
    {
        var expectedDays = dto.EndDate.DayNumber - dto.StartDate.DayNumber + 1;
        Assert.Equal(expectedDays, dto.SalesTrendSeries!.Count);

        for (var index = 0; index < expectedDays; index++)
        {
            var point = dto.SalesTrendSeries[index];
            Assert.Equal(dto.StartDate.AddDays(index), point.Date);
            Assert.Equal(0m, point.Amount);
            Assert.Equal(0m, point.NetAmount);
        }
    }

    private static void AssertRevenueVsExpensesSeries(DashboardDto dto)
    {
        var expectedDays = dto.EndDate.DayNumber - dto.StartDate.DayNumber + 1;
        Assert.Equal(expectedDays, dto.RevenueVsExpenses!.Count);

        for (var index = 0; index < expectedDays; index++)
        {
            var point = dto.RevenueVsExpenses[index];
            var salesTrendPoint = dto.SalesTrendSeries![index];
            Assert.Equal(dto.StartDate.AddDays(index), point.Date);
            Assert.Equal(salesTrendPoint.Date, point.Date);
            Assert.Equal(0m, point.Revenue);
            Assert.Equal(0m, point.Expenses);
        }
    }

    private void ConfigureReturn(Guid shopId, DateOnly from, DateOnly to, SaleReturn saleReturn)
    {
        _saleReturnRepository.GetPostedInRangeAsync(shopId, from, to, Arg.Any<CancellationToken>()).Returns([saleReturn]);
        _saleReturnRepository.GetBySaleIdsAsync(
            shopId,
            Arg.Any<IReadOnlyCollection<Guid>>(),
            Arg.Any<CancellationToken>()).Returns([saleReturn]);
    }
}
