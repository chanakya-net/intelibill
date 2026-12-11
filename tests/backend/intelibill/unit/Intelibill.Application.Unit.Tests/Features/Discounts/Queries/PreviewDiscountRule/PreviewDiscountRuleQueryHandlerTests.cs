using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Discounts.Queries.PreviewDiscountRule;
using Intelibill.Application.Features.Discounts.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Discounts.Queries.PreviewDiscountRule;

public partial class PreviewDiscountRuleQueryHandlerTests
{
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly IShopRepository _shopRepository = Substitute.For<IShopRepository>();
    private readonly IInventoryBatchRepository _batchRepository = Substitute.For<IInventoryBatchRepository>();
    private readonly IDiscountRuleRepository _discountRuleRepository = Substitute.For<IDiscountRuleRepository>();

    private PreviewDiscountRuleQueryHandler CreateHandler() =>
        new(_userRepository, _shopRepository, new DiscountRuleValidationService(_batchRepository, _discountRuleRepository));

    private static User MakeUser() =>
        User.CreateWithEmail("discount@test.com", "hash", "Test", "User");

    private static Shop MakeShop() =>
        Shop.Create("Test Shop", "123 St", "City", "State", "560001", null, null, null);

    private static ShopMembership MakeMembership(Guid shopId, Guid userId) =>
        ShopMembership.Create(shopId, userId, ShopRole.Owner, true);

    private static InventoryBatch MakeBatch(Guid shopId, decimal costPrice = 80m, decimal salesPrice = 100m, bool voided = false)
    {
        var result = InventoryBatch.Create(shopId, Guid.NewGuid(), "B-01",
            50m, costPrice, salesPrice * 1.1m, salesPrice, 0m, false, null, null, null, Guid.NewGuid());
        var batch = result.Value;
        if (voided)
        {
            batch.Void(Guid.NewGuid());
        }

        return batch;
    }

    private void SetupAuthSuccess(User user, Shop shop, ShopMembership membership)
    {
        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(membership);
    }

    [Fact]
    public async Task Handle_WhenUserNotFound_ReturnsNotFoundError()
    {
        _userRepository.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((User?)null);

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(Guid.NewGuid(), Guid.NewGuid(), DiscountRuleType.SalePercentage,
                10m, null, null, null, null, false),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("User.NotFound", result.FirstError.Code);
    }

    [Fact]
    public async Task Handle_WhenShopNotFound_ReturnsShopNotFoundError()
    {
        var user = MakeUser();
        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((Shop?)null);

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, Guid.NewGuid(), DiscountRuleType.SalePercentage,
                10m, null, null, null, null, false),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Shop.ShopNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task Handle_WhenMembershipNotFound_ReturnsMembershipNotFoundError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns((ShopMembership?)null);

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.SalePercentage,
                10m, null, null, null, null, false),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Shop.MembershipNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task Handle_WhenPercentageIsZero_ReturnsPreviewWithPercentageError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.SalePercentage,
                0m, null, null, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        var validationError = Assert.Single(result.Value.Errors);
        Assert.Equal("discount.error.percent_out_of_range", validationError.Code);
    }

    [Fact]
    public async Task Handle_WhenPercentageExceeds100_ReturnsPreviewWithPercentageError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.SalePercentage,
                101m, null, null, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        var validationError = Assert.Single(result.Value.Errors);
        Assert.Equal("discount.error.percent_out_of_range", validationError.Code);
    }

    [Fact]
    public async Task Handle_WhenWindowInvalid_ReturnsPreviewWithWindowError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);
        var now = DateTimeOffset.UtcNow;

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.SalePercentage,
                10m, null, null, now.AddDays(2), now.AddDays(1), false),
            CancellationToken.None);

        Assert.False(result.IsError);
        var validationError = Assert.Single(result.Value.Errors);
        Assert.Equal("discount.error.window_invalid", validationError.Code);
    }

    [Fact]
    public async Task Handle_SaleLevelRule_WhenNoSellableBatches_ReturnsInfoWithZeroCount()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        _batchRepository.GetByShopAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(Array.Empty<InventoryBatch>());

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.SalePercentage,
                10m, null, null, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(0, result.Value.AffectedCount);
        var validationInfo = Assert.Single(result.Value.Infos);
        Assert.Equal("discount.info.no_affected_batches", validationInfo.Code);
    }

    [Fact]
    public async Task Handle_SaleLevelRule_WhenBatchesExist_ReturnsAffectedCount()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var batch1 = MakeBatch(shop.Id, costPrice: 80m, salesPrice: 100m);
        var batch2 = MakeBatch(shop.Id, costPrice: 50m, salesPrice: 90m);

        _batchRepository.GetByShopAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(new[] { batch1, batch2 });

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.SalePercentage,
                5m, null, null, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(2, result.Value.AffectedCount);
        Assert.Empty(result.Value.Errors);
        Assert.Empty(result.Value.BelowCostSample);
        Assert.NotNull(result.Value.SafeMaxPercentage);
    }

    [Fact]
    public async Task Handle_SaleLevelRule_WhenDiscountBelowCostAndNotConfirmed_ReturnsConfirmationError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var batch = MakeBatch(shop.Id, costPrice: 95m, salesPrice: 100m);

        _batchRepository.GetByShopAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(new[] { batch });

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.SalePercentage,
                20m, null, null, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        var validationError = Assert.Single(result.Value.Errors);
        Assert.Equal("discount.error.below_cost_confirmation_required", validationError.Code);
        Assert.Single(result.Value.BelowCostSample);
    }

    [Fact]
    public async Task Handle_SaleLevelRule_WhenDiscountBelowCostAndConfirmed_NoConfirmationError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var batch = MakeBatch(shop.Id, costPrice: 95m, salesPrice: 100m);

        _batchRepository.GetByShopAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(new[] { batch });

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.SalePercentage,
                20m, null, null, null, null, true),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Empty(result.Value.Errors);
        Assert.Single(result.Value.BelowCostSample);
    }

    [Fact]
    public async Task Handle_SaleLevelRule_SafeMaxIsMinAcrossBatches()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        // batch1: salesPrice=100, costPrice=80 → safeMax = floor((1-80/100)*10000)/100 = 20.00
        // batch2: salesPrice=100, costPrice=90 → safeMax = floor((1-90/100)*10000)/100 = 10.00
        // min = 10.00
        var batch1 = MakeBatch(shop.Id, costPrice: 80m, salesPrice: 100m);
        var batch2 = MakeBatch(shop.Id, costPrice: 90m, salesPrice: 100m);

        _batchRepository.GetByShopAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(new[] { batch1, batch2 });

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.SalePercentage,
                5m, null, null, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(10.00m, result.Value.SafeMaxPercentage);
    }

    [Fact]
    public async Task Handle_SaleLevelRule_CapsAffectedSampleAtFive()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var batches = Enumerable.Range(1, 7)
            .Select(_ => MakeBatch(shop.Id, costPrice: 80m, salesPrice: 100m))
            .ToArray();

        _batchRepository.GetByShopAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(batches);

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.SalePercentage,
                5m, null, null, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(7, result.Value.AffectedCount);
        Assert.Equal(5, result.Value.AffectedSample.Count);
    }
}
