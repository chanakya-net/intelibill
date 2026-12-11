using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Items.Queries.GetItems;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Items.Queries.GetItems;

public class GetItemsQueryHandlerTests
{
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly IItemCatalogRepository _itemCatalogRepository = Substitute.For<IItemCatalogRepository>();
    private readonly IShopRepository _shopRepository = Substitute.For<IShopRepository>();
    private readonly IGstFilingProfileReader _gstFilingProfileReader = Substitute.For<IGstFilingProfileReader>();
    private readonly IBusinessClock _businessClock = Substitute.For<IBusinessClock>();

    private GetItemsQueryHandler CreateSut() =>
        new(
            _userRepository,
            _itemCatalogRepository,
            _shopRepository,
            _gstFilingProfileReader,
            _businessClock);

    [Fact]
    public async Task HandleAsync_WhenCallerNotInActiveShop_ReturnsForbidden()
    {
        var caller = User.CreateWithEmail("member@test.com", "hash", "Member", "One");
        _userRepository.GetByIdWithDetailsAsync(caller.Id, Arg.Any<CancellationToken>()).Returns(caller);

        var handler = CreateSut();
        var result = await handler.HandleAsync(new GetItemsQuery(caller.Id, Guid.NewGuid()), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Shop.MembershipNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenValid_ReturnsPagedCatalogAndSummary()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var manager = User.CreateWithEmail("manager@test.com", "hash", "Manager", "One");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);

        var ownerMembership = ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true);
        var managerMembership = ShopMembership.Create(shop.Id, manager.Id, ShopRole.Manager, false);
        shop.AddMembership(ownerMembership);
        shop.AddMembership(managerMembership);
        manager.AddShopMembership(managerMembership);

        _userRepository.GetByIdWithDetailsAsync(manager.Id, Arg.Any<CancellationToken>()).Returns(manager);

        var catalog = CreateItemCatalogueResult();

        ItemCatalogFilter? capturedFilter = null;
        _itemCatalogRepository.GetCatalogAsync(Arg.Do<ItemCatalogFilter>(filter => capturedFilter = filter), Arg.Any<CancellationToken>())
            .Returns(catalog);

        var handler = CreateSut();
        var result = await handler.HandleAsync(
            new GetItemsQuery(manager.Id, shop.Id, Search: "rice", Status: "active", PageNumber: 0, PageSize: 250),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(capturedFilter);
        Assert.Equal(shop.Id, capturedFilter!.ShopId);
        Assert.Equal("rice", capturedFilter.Search);
        Assert.Equal("active", capturedFilter.Status);
        Assert.Equal(1, capturedFilter.PageNumber);
        Assert.Equal(100, capturedFilter.PageSize);

        AssertPagedItems(result);
    }

    private static ItemCatalogResultReadModel CreateItemCatalogueResult()
    {
        var catalog = new ItemCatalogResultReadModel(
            Items:
            [
                new ItemCatalogReadModel(
                    Guid.NewGuid(),
                    "Milk",
                    "B001",
                    null,
                    "ltr",
                    true,
                    25m,
                    42m,
                    1050m,
                    10m,
                    "reorder",
                    "0401",
                    5m,
                    false,
                    null,
                    0),
                new ItemCatalogReadModel(
                    Guid.NewGuid(),
                    "Rice",
                    "B002",
                    "Premium",
                    "kg",
                    true,
                    0m,
                    60m,
                    0m,
                    0m,
                    "outOfStock",
                    null,
                    0m,
                    false,
                    "KG",
                    3),
            ],
            TotalCount: 2,
            Summary: new ItemCatalogSummaryReadModel(
                TotalItems: 2,
                ActiveItems: 2,
                InactiveItems: 0,
                RunningLowStockCount: 1,
                CriticalStockCount: 1,
                TotalStockValueAtSalesPrice: 1050m));
        return catalog;
    }

    private static void AssertPagedItems(
        ErrorOr.ErrorOr<Application.Features.Items.DTOs.ItemCatalogResultDto> result)
    {
        Assert.Equal(2, result.Value.TotalCount);
        Assert.Equal(1, result.Value.PageNumber);
        Assert.Equal(100, result.Value.PageSize);
        Assert.Equal(2, result.Value.Items.Count);

        Assert.Equal("Milk", result.Value.Items[0].Name);
        Assert.Equal(25m, result.Value.Items[0].CurrentStock);
        Assert.Equal(42m, result.Value.Items[0].UnitPrice);
        Assert.Equal(1050m, result.Value.Items[0].StockValueAtSalesPrice);
        Assert.Equal(10m, result.Value.Items[0].ReorderLevel);
        Assert.Equal("reorder", result.Value.Items[0].StockStatus);

        Assert.Equal(2, result.Value.Summary.TotalItems);
        Assert.Equal(2, result.Value.Summary.ActiveItems);
        Assert.Equal(0, result.Value.Summary.InactiveItems);
        Assert.Equal(1, result.Value.Summary.RunningLowStockCount);
        Assert.Equal(1, result.Value.Summary.CriticalStockCount);
        Assert.Equal(1050m, result.Value.Summary.TotalStockValueAtSalesPrice);
    }

    [Fact]
    public async Task HandleAsync_ForRegularShopAboveFiveCrore_PassesSixDigitMinimumAndGapFilter()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var shop = Shop.Create("Main", "Address", "City", "Karnataka", "560001", null, null, "29AAPFU0939F1ZR");
        Assert.False(shop.DeclareTaxProfile(
            "Main Pvt Ltd",
            "29",
            TaxRegime.Regular,
            "29AAPFU0939F1ZR",
            null,
            EInvoiceStatus.BelowThreshold,
            owner.Id,
            DateTimeOffset.UtcNow).IsError);
        var membership = ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true);
        owner.AddShopMembership(membership);
        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _businessClock.Today(shop.BusinessTimeZoneId).Returns(new DateOnly(2026, 11, 3));
        _gstFilingProfileReader.InForceOnAsync(shop.Id, new DateOnly(2026, 11, 3), Arg.Any<CancellationToken>())
            .Returns(
                new GstFilingProfileInForce(1, new DateOnly(2026, 4, 1), GstFilingFrequency.Monthly, AggregateTurnoverBand.AboveFiveCrore));

        ItemCatalogFilter? captured = null;
        _itemCatalogRepository.GetCatalogAsync(Arg.Do<ItemCatalogFilter>(f => captured = f), Arg.Any<CancellationToken>())
            .Returns(new ItemCatalogResultReadModel(
                [],
                0,
                new ItemCatalogSummaryReadModel(0, 0, 0, 0, 0, 0m),
                new GstGapCounts(1, 2, 3)));

        var result = await CreateSut().HandleAsync(
            new GetItemsQuery(owner.Id, shop.Id, GstGap: GstCatalogueGap.ShortHsn),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(captured);
        Assert.Equal(GstCatalogueGap.ShortHsn, captured!.GstGap);
        Assert.Equal(6, captured.MinimumHsnDigits);
        Assert.Equal(new GstGapCounts(1, 2, 3), result.Value.GstGaps);
    }
}
