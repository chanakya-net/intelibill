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
    private static readonly SalesHistorySummaryReadModel DefaultSummary = new(0m, 0, 0m);
    private static readonly JsonSerializerOptions CamelCaseJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };
    private static readonly string[] RemovedDashboardFields =
    [
        "salesBooked",
        "wastageCost",
        "cashCollected",
        "profitBeforeTax",
        "profitAfterTax",
        "expenseRecorded",
        "expenseCorrection",
        "creditSalesAmount",
        "creditSalesPercentage",
        "paymentMix",
        "creditNoteSettlementAmount",
        "creditShareWarning",
        "runningLowStockCount",
        "criticalStockCount",
        "rankedShortageList",
        "highestDueCustomer",
        "topFiveDueCustomers",
        "profitTrendSeries",
        "paymentMixTrendSeries",
        "previousPeriodSummary",
    ];

    private readonly ISaleRepository _saleRepository = Substitute.For<ISaleRepository>();
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly IShopRepository _shopRepository = Substitute.For<IShopRepository>();
    private readonly IExpenseRepository _expenseRepository = Substitute.For<IExpenseRepository>();
    private readonly IInventoryBatchRepository _inventoryBatchRepository = Substitute.For<IInventoryBatchRepository>();
    private readonly ICustomerLedgerEntryRepository _customerLedgerEntryRepository = Substitute.For<ICustomerLedgerEntryRepository>();
    private readonly IPurchaseOrderRepository _purchaseOrderRepository = Substitute.For<IPurchaseOrderRepository>();
    private readonly ISupplierLedgerEntryRepository _supplierLedgerEntryRepository = Substitute.For<ISupplierLedgerEntryRepository>();
    private readonly IInventoryRepository _inventoryRepository = Substitute.For<IInventoryRepository>();
    private readonly ISaleReturnRepository _saleReturnRepository = Substitute.For<ISaleReturnRepository>();
    private readonly IInventoryAdjustmentRepository _inventoryAdjustmentRepository = Substitute.For<IInventoryAdjustmentRepository>();
    private readonly ProfitLossReportBuilder _profitLossReportBuilder;
    private readonly GetDashboardQueryHandler _handler;

    public GetDashboardQueryHandlerTests()
    {
        _profitLossReportBuilder = new ProfitLossReportBuilder(
            _saleRepository,
            new ReturnAdjustmentReader(_saleReturnRepository, _saleRepository, Substitute.For<ICreditNoteRepository>()),
            _inventoryAdjustmentRepository,
            BusinessTestDoubles.RealClock(),
            _expenseRepository,
            new SaleCancellationAdjustmentReader(Substitute.For<ISaleCancellationRepository>()));
        _handler = new GetDashboardQueryHandler(
            _saleRepository,
            _expenseRepository,
            _inventoryBatchRepository,
            _customerLedgerEntryRepository,
            _purchaseOrderRepository,
            _supplierLedgerEntryRepository,
            _inventoryRepository,
            _profitLossReportBuilder,
            BusinessTestDoubles.AnyShop(),
            BusinessTestDoubles.RealClock());
        ConfigureSummary(DefaultSummary);
        ConfigureLatestSales([]);
        ConfigureExpenseSum(0m);
        ConfigureStockValue(0m);
        ConfigureCustomerCreditDue(0m);
        ConfigurePendingPurchaseOrderAlerts([]);
        ConfigureExpiringBatchAlerts([]);
        ConfigureSupplierPayables(0m);
        ConfigureLowStockCount(0);
        ConfigureEmptyProfitLossData();
        ConfigureSalesTrend([]);
        ConfigureExpenseTrend([]);
        ConfigureLowStockAlerts([]);
    }

    [Fact]
    public async Task HandleAsync_WithNoDateParams_ReturnsDefaultAppliedRangeAndZeroFilledTrend()
    {
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, null, "Owner");
        var before = DateTimeOffset.UtcNow;

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        var after = DateTimeOffset.UtcNow;
        Assert.False(result.IsError);
        Assert.InRange(result.Value.GeneratedAt, before, after);
        Assert.Equal(result.Value.EndDate.AddDays(-29), result.Value.StartDate);
        AssertSkeletonShape(result.Value);
        await _saleRepository.Received(1).GetHistorySummaryAsync(
            query.ShopId,
            result.Value.StartDate,
            result.Value.EndDate,
            Arg.Any<CancellationToken>());
        await _saleRepository.Received(1).GetDailySalesTrendAsync(
            query.ShopId,
            result.Value.StartDate,
            result.Value.EndDate,
            Arg.Any<CancellationToken>());
        await _saleRepository.Received(1).GetLatestDashboardSalesAsync(query.ShopId, Arg.Any<CancellationToken>());
        await _customerLedgerEntryRepository.Received(1).GetCustomerCreditDueAsync(query.ShopId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WithExplicitDateRange_UsesProvidedRange()
    {
        var from = new DateOnly(2026, 5, 1);
        var to = new DateOnly(2026, 5, 31);
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), from, to, "Manager");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(from, result.Value.StartDate);
        Assert.Equal(to, result.Value.EndDate);
        AssertSkeletonShape(result.Value);
        await _saleRepository.Received(1).GetHistorySummaryAsync(
            query.ShopId,
            from,
            to,
            Arg.Any<CancellationToken>());
        await _saleRepository.Received(1).GetDailySalesTrendAsync(
            query.ShopId,
            from,
            to,
            Arg.Any<CancellationToken>());
        await _saleRepository.Received(1).GetLatestDashboardSalesAsync(query.ShopId, Arg.Any<CancellationToken>());
        await _customerLedgerEntryRepository.Received(1).GetCustomerCreditDueAsync(query.ShopId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WithSummaryData_PopulatesInvoiceCountAndRevenue()
    {
        var summary = new SalesHistorySummaryReadModel(412.75m, 18, 12.25m);
        ConfigureSummary(summary);
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, null, "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(18, result.Value.SalesCount);
        Assert.False(result.Value.HasNoSalesActivity);
        Assert.Equal(412.75m, result.Value.SalesRevenue);
        Assert.Equal(0m, result.Value.CustomerCreditDue);
        Assert.Equal(412.75m, result.Value.NetSalesBooked);
    }

    [Fact]
    public async Task HandleAsync_WithCustomerCreditDue_PopulatesKpi()
    {
        ConfigureCustomerCreditDue(1250m);
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), null, null, "Owner");

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(1250m, result.Value.CustomerCreditDue);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_WithNetProfitData_UsesProfitLossSummaryForAppliedRange()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        var from = new DateOnly(2026, 5, 1);
        var to = new DateOnly(2026, 5, 7);
        var query = new GetDashboardQuery(user.Id, shop.Id, from, to, "Owner");

        var saleItem = SaleItem.CreateGoods(
            shop.Id,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Item",
            "BC-001",
            1m,
            80m,
            100m,
            100m,
            0m,
            false,
            false);
        var sale = TestSales.Create(
            shop.Id,
            "INV-001",
            null,
            "Customer",
            null,
            PaymentMethod.Cash,
            new DateTimeOffset(2026, 5, 2, 10, 0, 0, TimeSpan.Zero),
            100m,
            0m,
            100m,
            0m,
            [saleItem]);
        var saleReturn = SaleReturn.Record(
            shop.Id,
            sale.Id,
            "RET-001",
            new DateTimeOffset(2026, 5, 3, 10, 0, 0, TimeSpan.Zero),
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(new DateTimeOffset(2026, 5, 3, 10, 0, 0, TimeSpan.Zero)),
            Guid.NewGuid(),
            null,
            30m,
            0m,
            30m,
            ReturnPayoutDestination.Refund,
            30m,
            0m,
            null,
            null,
            [new SaleReturnLineInput(
                shop.Id,
                saleItem.Id,
                1m,
                SaleReturnCondition.Restockable,
                80m,
                100m,
                0m,
                false,
                30m,
                30m,
                30m,
                0m,
                null)]).Value.Posted();
        var adjustment = CreateDashboardAdjustment(user, shop);

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(membership);
        _saleRepository.GetByShopAndDateRangeAsync(shop.Id, from, to, Arg.Any<CancellationToken>()).Returns([sale]);
        _saleReturnRepository.GetPostedInRangeAsync(shop.Id, from, to, Arg.Any<CancellationToken>()).Returns([saleReturn]);
        _inventoryAdjustmentRepository.GetPostedInRangeAsync(
            shop.Id,
            BusinessTestDoubles.RealClock().GetUtcWindow(from, to, shop.BusinessTimeZoneId),
            Arg.Any<CancellationToken>()).Returns([adjustment]);

        await VerifyNetProfitAsync(shop, from, to, query);
    }
#pragma warning restore CA1506

    private static InventoryAdjustment CreateDashboardAdjustment(User user, Shop shop)
    {
        var adjustment = InventoryAdjustment.Create(
            shop.Id,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "ADJ-001",
            InventoryAdjustmentDirection.Decrease,
            InventoryAdjustmentReason.Damaged,
            1m,
            5m,
            5m,
            5m,
            4m,
            5m,
            4m,
            new DateTimeOffset(2026, 5, 4, 10, 0, 0, TimeSpan.Zero),
            user.Id,
            null,
            user.Id).Value;
        return adjustment;
    }

    private async Task VerifyNetProfitAsync(
        Shop shop,
        DateOnly from,
        DateOnly to,
        GetDashboardQuery query)
    {
        var expectedSummary = await _profitLossReportBuilder.BuildAsync(
            shop.Id,
            shop.BusinessTimeZoneId,
            from,
            to,
            null,
            null,
            CancellationToken.None);
        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(expectedSummary.Summary.NetProfitAfterTax, result.Value.NetProfit);
        Assert.NotNull(result.Value.Economics);
        Assert.Equal(expectedSummary.Summary.Economics!.GrossTradingProfit, result.Value.Economics.GrossTradingProfit);
        Assert.Equal(expectedSummary.Summary.Economics.OperatingProfitStatus, result.Value.Economics.OperatingProfitStatus);
        Assert.Null(result.Value.NetProfitChangePercent);
        Assert.NotEqual(20m, result.Value.NetProfit);
    }

    [Fact]
    public async Task HandleAsync_WithPositiveNetProfitChange_PopulatesPercentChange()
    {
        var shopId = Guid.NewGuid();
        var from = new DateOnly(2026, 5, 8);
        var to = new DateOnly(2026, 5, 14);
        var previousPeriod = GetPreviousPeriodRange(from, to);
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, from, to, "Owner");

        ConfigureProfitLossSales(shopId, from, to, 150m);
        ConfigureProfitLossSales(shopId, previousPeriod.From, previousPeriod.To, 100m);

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(50m, result.Value.NetProfitChangePercent);
    }

    [Fact]
    public async Task HandleAsync_WithNegativeNetProfitChange_PopulatesPercentChange()
    {
        var shopId = Guid.NewGuid();
        var from = new DateOnly(2026, 5, 8);
        var to = new DateOnly(2026, 5, 14);
        var previousPeriod = GetPreviousPeriodRange(from, to);
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, from, to, "Owner");

        ConfigureProfitLossSales(shopId, from, to, 75m);
        ConfigureProfitLossSales(shopId, previousPeriod.From, previousPeriod.To, 150m);

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(-50m, result.Value.NetProfitChangePercent);
    }

    [Fact]
    public async Task HandleAsync_WithPreviousNetProfitZero_ReturnsNullPercentChange()
    {
        var shopId = Guid.NewGuid();
        var from = new DateOnly(2026, 5, 8);
        var to = new DateOnly(2026, 5, 14);
        var previousPeriod = GetPreviousPeriodRange(from, to);
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, from, to, "Owner");

        ConfigureProfitLossSales(shopId, from, to, 150m);
        ConfigureProfitLossSales(shopId, previousPeriod.From, previousPeriod.To, 0m);

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Null(result.Value.NetProfitChangePercent);
    }

    [Fact]
    public async Task HandleAsync_IncludesLatestSales_RegardlessOfDashboardRange()
    {
        var from = new DateOnly(2026, 5, 1);
        var to = new DateOnly(2026, 5, 31);
        var query = new GetDashboardQuery(Guid.NewGuid(), Guid.NewGuid(), from, to, "Owner");
        var latestSales = new[]
        {
            new DashboardLatestSaleReadModel(
                Guid.NewGuid(),
                "INV-003",
                "Walk-in Customer",
                new DateTimeOffset(2026, 5, 31, 15, 45, 0, TimeSpan.Zero),
                980m),
            new DashboardLatestSaleReadModel(
                Guid.NewGuid(),
                "INV-002",
                "Arun Kumar",
                new DateTimeOffset(2026, 5, 30, 11, 15, 0, TimeSpan.Zero),
                1200m),
        };
        ConfigureLatestSales(latestSales);

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(
            latestSales.Select(s => new DashboardLatestSaleDto(s.SaleId, s.InvoiceNumber, s.CustomerDisplayName, s.SoldAt, s.TotalAmount)),
            result.Value.LatestSales);
        await _saleRepository.Received(1).GetLatestDashboardSalesAsync(query.ShopId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WithPendingPurchaseOrders_PopulatesAlertRows()
    {
        var shopId = Guid.NewGuid();
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, null, null, "Owner");
        var pendingAlerts = new[]
        {
            new PendingPurchaseOrderAlertReadModel(
                Guid.NewGuid(),
                "PO-1001",
                "Acme Traders",
                PurchaseOrderStatus.PartiallyReceived,
                new DateTimeOffset(2026, 6, 9, 9, 30, 0, TimeSpan.Zero)),
            new PendingPurchaseOrderAlertReadModel(
                Guid.NewGuid(),
                "PO-1000",
                null,
                PurchaseOrderStatus.Placed,
                new DateTimeOffset(2026, 6, 8, 9, 30, 0, TimeSpan.Zero)),
        };
        ConfigurePendingPurchaseOrderAlerts(pendingAlerts);

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(2, result.Value.Alerts.Count);
        Assert.Equal(
            new DashboardAlertDto(
                "PendingPurchaseOrder",
                0,
                "Pending purchase order",
                "PO-1001 from Acme Traders has been partially received.",
                "Review purchase orders",
                "/inventory/purchase-orders"),
            result.Value.Alerts[0]);
        Assert.Equal(
            new DashboardAlertDto(
                "PendingPurchaseOrder",
                1,
                "Pending purchase order",
                "PO-1000 is waiting for goods receipt.",
                "Review purchase orders",
                "/inventory/purchase-orders"),
            result.Value.Alerts[1]);

        await _purchaseOrderRepository.Received(1).GetPendingPurchaseOrderAlertsAsync(
            shopId,
            Arg.Any<CancellationToken>());
        await _inventoryBatchRepository.Received(1).GetExpiringBatchAlertsAsync(
            shopId,
            Arg.Any<DateOnly>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WithExpiringBatches_PopulatesAlertRows()
    {
        var shopId = Guid.NewGuid();
        var query = new GetDashboardQuery(Guid.NewGuid(), shopId, null, null, "Manager");
        var today = BusinessTestDoubles.RealClock().Today(BusinessTimeZones.DefaultId);
        var expiringAlerts = new[]
        {
            new ExpiringBatchAlertReadModel(
                Guid.NewGuid(),
                "Rice",
                "B-002",
                today.AddDays(2),
                10m),
            new ExpiringBatchAlertReadModel(
                Guid.NewGuid(),
                "Milk",
                "B-001",
                today.AddDays(1),
                4m),
        };
        ConfigureExpiringBatchAlerts(expiringAlerts);

        var result = await _handler.HandleAsync(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(2, result.Value.Alerts.Count);
        var riceExpiryDate = today.AddDays(2).ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        var milkExpiryDate = today.AddDays(1).ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        Assert.Equal("ExpiringBatch", result.Value.Alerts[0].AlertType);
        Assert.Equal("Expiring batch", result.Value.Alerts[0].Title);
        Assert.Equal($"Rice batch B-002 expires on {riceExpiryDate}.", result.Value.Alerts[0].Message);
        Assert.Equal("Review batches", result.Value.Alerts[0].ActionLabel);
        Assert.Equal("/inventory/batches", result.Value.Alerts[0].ActionRoute);
        Assert.Equal("ExpiringBatch", result.Value.Alerts[1].AlertType);
        Assert.Equal("Expiring batch", result.Value.Alerts[1].Title);
        Assert.Equal($"Milk batch B-001 expires on {milkExpiryDate}.", result.Value.Alerts[1].Message);
        Assert.Equal("Review batches", result.Value.Alerts[1].ActionLabel);
        Assert.Equal("/inventory/batches", result.Value.Alerts[1].ActionRoute);

        await _inventoryBatchRepository.Received(1).GetExpiringBatchAlertsAsync(
            shopId,
            Arg.Any<DateOnly>(),
            Arg.Any<CancellationToken>());
    }
}
