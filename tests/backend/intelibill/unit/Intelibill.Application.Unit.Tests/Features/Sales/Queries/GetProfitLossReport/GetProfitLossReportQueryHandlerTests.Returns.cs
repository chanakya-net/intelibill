using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Application.Features.Sales.Queries.GetProfitLossReport;
using Intelibill.Application.Unit.Tests.Features.Exports.Accounting;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Queries.GetProfitLossReport;

public partial class GetProfitLossReportQueryHandlerTests
{
    [Fact]
    public async Task Handle_VoidInPeriod_AddsReversalRow_AndRetainsOriginalLossUntilItsLaterVoid()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        var from = new DateOnly(2026, 5, 1);
        var to = new DateOnly(2026, 5, 7);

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
        var activeReturn = CreateActiveReturn(shop, saleItem, sale);
        var voidedReturn = CreateVoidedReturn(user, shop, saleItem, sale);

        var decrease = CreateStockDecrease(user, shop);
        var increase = InventoryAdjustment.Create(
            shop.Id,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "ADJ-GAIN",
            InventoryAdjustmentDirection.Increase,
            InventoryAdjustmentReason.FoundStock,
            1m,
            40m,
            40m,
            5m,
            6m,
            5m,
            6m,
            new DateTimeOffset(2026, 5, 6, 10, 0, 0, TimeSpan.Zero),
            user.Id,
            null,
            user.Id).Value;
        var voidedDecrease = CreateVoidedDecrease(user, shop);

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(membership);
        _saleRepository.GetByShopAndDateRangeAsync(shop.Id, from, to, Arg.Any<CancellationToken>()).Returns([sale]);
        _saleReturnRepository.GetPostedInRangeAsync(shop.Id, from, to, Arg.Any<CancellationToken>()).Returns([activeReturn, voidedReturn]);
        _saleReturnRepository.GetBySaleIdsAsync(
            shop.Id,
            Arg.Any<IReadOnlyCollection<Guid>>(),
            Arg.Any<CancellationToken>()).Returns([activeReturn, voidedReturn]);
        _inventoryAdjustmentRepository.GetPostedInRangeAsync(
            shop.Id,
            Arg.Any<UtcDateWindow>(),
            Arg.Any<CancellationToken>()).Returns([decrease, increase, voidedDecrease]);

        var result = await CreateHandler().Handle(new GetProfitLossReportQuery(user.Id, shop.Id, from, to), CancellationToken.None);

        AssertReversalSummary(result);
    }

    private static SaleReturn CreateActiveReturn(Shop shop, SaleItem saleItem, Sale sale)
    {
        var activeReturn = SaleReturn.Record(
            shop.Id,
            sale.Id,
            "RET-001",
            new DateTimeOffset(2026, 5, 3, 10, 0, 0, TimeSpan.Zero),
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(new DateTimeOffset(2026, 5, 3, 10, 0, 0, TimeSpan.Zero)),
            Guid.NewGuid(),
            null,
            100m,
            0m,
            100m,
            ReturnPayoutDestination.Refund,
            100m,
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
                100m,
                100m,
                100m,
                0m,
                null)]).Value.Posted();
        return activeReturn;
    }

    private static SaleReturn CreateVoidedReturn(
        User user,
        Shop shop,
        SaleItem saleItem,
        Sale sale)
    {
        var voidedReturn = SaleReturn.Record(
            shop.Id,
            sale.Id,
            "RET-VOID",
            new DateTimeOffset(2026, 5, 4, 10, 0, 0, TimeSpan.Zero),
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(new DateTimeOffset(2026, 5, 4, 10, 0, 0, TimeSpan.Zero)),
            Guid.NewGuid(),
            null,
            100m,
            0m,
            100m,
            ReturnPayoutDestination.Refund,
            100m,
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
                100m,
                100m,
                100m,
                0m,
                null)]).Value.Posted();
        voidedReturn.Void(
            new DateTimeOffset(2026, 5, 6, 12, 0, 0, TimeSpan.Zero),
            global::Intelibill.Domain.Common.BusinessCalendar.DateOf(new DateTimeOffset(2026, 5, 6, 12, 0, 0, TimeSpan.Zero)),
            user.Id,
            "Mistake");
        return voidedReturn;
    }

    private static InventoryAdjustment CreateStockDecrease(User user, Shop shop)
    {
        var decrease = InventoryAdjustment.Create(
            shop.Id,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "ADJ-LOSS",
            InventoryAdjustmentDirection.Decrease,
            InventoryAdjustmentReason.Damaged,
            1m,
            40m,
            40m,
            5m,
            4m,
            5m,
            4m,
            new DateTimeOffset(2026, 5, 5, 10, 0, 0, TimeSpan.Zero),
            user.Id,
            null,
            user.Id).Value;
        return decrease;
    }

    private static InventoryAdjustment CreateVoidedDecrease(User user, Shop shop)
    {
        var voidedDecrease = InventoryAdjustment.Create(
            shop.Id,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "ADJ-VOID",
            InventoryAdjustmentDirection.Decrease,
            InventoryAdjustmentReason.Expired,
            1m,
            40m,
            40m,
            5m,
            4m,
            5m,
            4m,
            new DateTimeOffset(2026, 5, 6, 10, 0, 0, TimeSpan.Zero),
            user.Id,
            null,
            user.Id).Value;
        voidedDecrease.Void(DateTimeOffset.UtcNow, user.Id, "Mistake", Guid.NewGuid());
        return voidedDecrease;
    }

    private static void AssertReversalSummary(ErrorOr.ErrorOr<ProfitLossReportResultDto> result)
    {
        Assert.False(result.IsError);
        Assert.Equal(
            ["INV-001 / RET-VOID (void)", "ADJ-VOID", "ADJ-LOSS", "INV-001 / RET-VOID", "INV-001 / RET-001", "INV-001"],
            result.Value.Items.Select(x => x.ReferenceNumber).ToArray());
        Assert.DoesNotContain(result.Value.Items, x => x.ReferenceNumber == "ADJ-GAIN");

        var voidedRows = result.Value.Items.Where(x => x.ReferenceNumber.Contains("RET-VOID", StringComparison.Ordinal)).ToList();
        Assert.Single(voidedRows, x => x.IsReversal);
        Assert.Equal(0m, voidedRows.Sum(x => x.RevenueAfterTax));
        Assert.Equal(0m, voidedRows.Sum(x => x.TotalCost));
        Assert.Equal(0m, voidedRows.Sum(x => x.ProfitAfterTax));
        Assert.Equal(2, result.Value.Summary.ReturnCount);
        Assert.Equal(2, result.Value.Summary.AdjustmentCount);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task Handle_ReturnVoidedInLaterPeriod_PostsOnlyTheReversalThere()
#pragma warning restore CA1506
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        var sale = ReturnAccountingFixtures.Sale(shop.Id);
        var saleReturn = ReturnAccountingFixtures.Return(sale, approved: 118m, taxable: 100m, tax: 18m);
        saleReturn.Void(
            new DateTimeOffset(2026, 7, 2, 9, 0, 0, TimeSpan.Zero),
            global::Intelibill.Domain.Common.BusinessCalendar.DateOf(new DateTimeOffset(2026, 7, 2, 9, 0, 0, TimeSpan.Zero)),
            user.Id,
            "Wrong customer");
        var from = new DateOnly(2026, 7, 1);
        var to = new DateOnly(2026, 7, 31);

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(membership);
        _saleRepository.GetByShopAndDateRangeAsync(shop.Id, from, to, Arg.Any<CancellationToken>()).Returns(Array.Empty<Sale>());
        _saleRepository.GetByIdsAsync(shop.Id, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([sale]);
        _saleReturnRepository.GetPostedInRangeAsync(shop.Id, from, to, Arg.Any<CancellationToken>()).Returns([saleReturn]);
        _saleReturnRepository.GetBySaleIdsAsync(
            shop.Id,
            Arg.Any<IReadOnlyCollection<Guid>>(),
            Arg.Any<CancellationToken>()).Returns([saleReturn]);
        _inventoryAdjustmentRepository.GetPostedInRangeAsync(
            shop.Id,
            Arg.Any<UtcDateWindow>(),
            Arg.Any<CancellationToken>()).Returns(Array.Empty<InventoryAdjustment>());

        var result = await CreateHandler().Handle(new GetProfitLossReportQuery(user.Id, shop.Id, from, to), CancellationToken.None);

        Assert.False(result.IsError);
        var row = Assert.Single(result.Value.Items);
        Assert.True(row.IsReversal);
        Assert.Equal("INV-001 / RET-001 (void)", row.ReferenceNumber);
        Assert.Equal(new DateTimeOffset(2026, 7, 2, 9, 0, 0, TimeSpan.Zero), row.OccurredAt);
        Assert.Equal(118m, row.RevenueAfterTax);
        Assert.Equal(100m, row.RevenueBeforeTax);
        Assert.Equal(80m, row.TotalCost);
        Assert.Equal(0, result.Value.Summary.ReturnCount);
    }

    [Fact]
    public async Task Handle_ReturnRevenue_UsesThePostedTaxSplit()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        var sale = ReturnAccountingFixtures.Sale(shop.Id);
        var saleReturn = ReturnAccountingFixtures.Return(sale, approved: 100m, taxable: 84.75m, tax: 15.25m);
        var from = new DateOnly(2026, 6, 1);
        var to = new DateOnly(2026, 6, 30);

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(membership);
        _saleRepository.GetByShopAndDateRangeAsync(shop.Id, from, to, Arg.Any<CancellationToken>()).Returns([sale]);
        _saleReturnRepository.GetPostedInRangeAsync(shop.Id, from, to, Arg.Any<CancellationToken>()).Returns([saleReturn]);
        _saleReturnRepository.GetBySaleIdsAsync(
            shop.Id,
            Arg.Any<IReadOnlyCollection<Guid>>(),
            Arg.Any<CancellationToken>()).Returns([saleReturn]);
        _inventoryAdjustmentRepository.GetPostedInRangeAsync(
            shop.Id,
            Arg.Any<UtcDateWindow>(),
            Arg.Any<CancellationToken>()).Returns(Array.Empty<InventoryAdjustment>());

        var result = await CreateHandler().Handle(
            new GetProfitLossReportQuery(user.Id, shop.Id, from, to, Type: "saleReturn"),
            CancellationToken.None);

        Assert.False(result.IsError);
        var posted = Assert.Single(result.Value.Items, x => x.ReferenceNumber == "INV-001 / RET-001");
        Assert.Equal(-100m, posted.RevenueAfterTax);
        Assert.Equal(-84.75m, posted.RevenueBeforeTax);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task Handle_ReturnsZeroMarginWhenCostIsZero()
#pragma warning restore CA1506
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        var from = new DateOnly(2026, 5, 1);
        var to = new DateOnly(2026, 5, 7);

        var serviceItem = SaleItem.CreateService(shop.Id, Guid.NewGuid(), "Consulting", "SRV-001", 1m, 0m, 150m, 150m, 0m, false, false);
        var sale = TestSales.Create(
            shop.Id,
            "INV-SRV",
            null,
            "Service Customer",
            null,
            PaymentMethod.Cash,
            new DateTimeOffset(2026, 5, 2, 10, 0, 0, TimeSpan.Zero),
            150m,
            0m,
            150m,
            0m,
            [serviceItem]);

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(membership);
        _saleRepository.GetByShopAndDateRangeAsync(shop.Id, from, to, Arg.Any<CancellationToken>()).Returns([sale]);
        _saleReturnRepository.GetPostedInRangeAsync(shop.Id, from, to, Arg.Any<CancellationToken>()).Returns(Array.Empty<SaleReturn>());
        _inventoryAdjustmentRepository.GetPostedInRangeAsync(
            shop.Id,
            Arg.Any<UtcDateWindow>(),
            Arg.Any<CancellationToken>()).Returns(Array.Empty<InventoryAdjustment>());

        var result = await CreateHandler().Handle(new GetProfitLossReportQuery(user.Id, shop.Id, from, to), CancellationToken.None);

        Assert.False(result.IsError);
        var row = Assert.Single(result.Value.Items);
        Assert.Equal(0m, row.TotalCost);
        Assert.Null(row.MarginPercent);
        Assert.Null(result.Value.Summary.AverageMarginPercent);
        Assert.Equal(100m, result.Value.Summary.Economics!.GrossMarginPercent);
        Assert.Null(result.Value.Summary.Economics.MarkupPercent);
        Assert.Null(result.Value.Summary.Economics.OperatingProfit);
        Assert.Equal("ServiceCostsUnmodeled", result.Value.Summary.Economics.OperatingProfitStatus);
    }
}
