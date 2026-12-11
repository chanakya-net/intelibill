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
    [Fact]
    public async Task Handle_BatchRule_WhenBatchIdMissing_ReturnsPreviewWithBatchRequiredError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.BatchPercentage,
                10m, null, null, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        var validationError = Assert.Single(result.Value.Errors);
        Assert.Equal("discount.error.batch_required", validationError.Code);
    }

    [Fact]
    public async Task Handle_BatchRule_WhenBatchNotFound_ReturnsPreviewWithBatchNotFoundError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        _batchRepository.GetByIdWithItemAsync(Arg.Any<Guid>(), shop.Id, Arg.Any<CancellationToken>())
            .Returns((InventoryBatch?)null);

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.BatchPercentage,
                10m, null, Guid.NewGuid(), null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        var validationError = Assert.Single(result.Value.Errors);
        Assert.Equal("discount.error.batch_not_found", validationError.Code);
    }

    [Fact]
    public async Task Handle_BatchRule_WhenBatchIsVoided_ReturnsPreviewWithVoidedError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var batchId = Guid.NewGuid();
        var voidedBatch = MakeBatch(shop.Id, voided: true);

        _batchRepository.GetByIdWithItemAsync(batchId, shop.Id, Arg.Any<CancellationToken>())
            .Returns(voidedBatch);
        _discountRuleRepository.GetAllActiveByBatchAsync(shop.Id, batchId, Arg.Any<CancellationToken>())
            .Returns(Array.Empty<DiscountRule>());

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.BatchPercentage,
                10m, null, batchId, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Contains(result.Value.Errors, e => e.Code == "discount.error.batch_voided");
        Assert.Equal(0, result.Value.AffectedCount);
        Assert.Empty(result.Value.AffectedSample);
        Assert.Empty(result.Value.BelowCostSample);
    }

    [Fact]
    public async Task Handle_BatchRule_WhenBatchIsVoidedAndBelowCost_BelowCostSampleIsEmpty()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var batchId = Guid.NewGuid();
        // costPrice > discountedPrice so it would be below-cost if the batch were active
        var voidedBatch = MakeBatch(shop.Id, costPrice: 95m, salesPrice: 100m, voided: true);

        _batchRepository.GetByIdWithItemAsync(batchId, shop.Id, Arg.Any<CancellationToken>())
            .Returns(voidedBatch);
        _discountRuleRepository.GetAllActiveByBatchAsync(shop.Id, batchId, Arg.Any<CancellationToken>())
            .Returns(Array.Empty<DiscountRule>());

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.BatchPercentage,
                20m, null, batchId, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(0, result.Value.AffectedCount);
        Assert.Empty(result.Value.AffectedSample);
        Assert.Empty(result.Value.BelowCostSample);
        Assert.Contains(result.Value.Errors, e => e.Code == "discount.error.batch_voided");
    }

    [Fact]
    public async Task Handle_BatchRule_WhenOverlappingWindowExists_ReturnsOverlapError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var batchId = Guid.NewGuid();
        var batch = MakeBatch(shop.Id, costPrice: 80m, salesPrice: 100m);

        _batchRepository.GetByIdWithItemAsync(batchId, shop.Id, Arg.Any<CancellationToken>())
            .Returns(batch);

        // Existing rule with open-ended window (always overlaps)
        var existingRule = DiscountRule.Create(
            shop.Id, DiscountRuleType.BatchPercentage, "Existing Rule", null,
            batchId, 5m, null, null, null, false, null, user.Id).Value;

        _discountRuleRepository.GetAllActiveByBatchAsync(shop.Id, batchId, Arg.Any<CancellationToken>())
            .Returns(new[] { existingRule });

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.BatchPercentage,
                10m, null, batchId, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Contains(result.Value.Errors, e => e.Code == "discount.error.overlap");
    }

    [Fact]
    public async Task Handle_BatchRule_WhenNonOverlappingWindowExists_NoOverlapError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var batchId = Guid.NewGuid();
        var batch = MakeBatch(shop.Id, costPrice: 80m, salesPrice: 100m);
        var now = DateTimeOffset.UtcNow;

        _batchRepository.GetByIdWithItemAsync(batchId, shop.Id, Arg.Any<CancellationToken>())
            .Returns(batch);

        // Existing rule ends yesterday — no overlap with a new rule starting tomorrow
        var existingRule = DiscountRule.Create(
            shop.Id, DiscountRuleType.BatchPercentage, "Past Rule", null,
            batchId, 5m, null, now.AddDays(-10), now.AddDays(-1), false, null, user.Id).Value;

        _discountRuleRepository.GetAllActiveByBatchAsync(shop.Id, batchId, Arg.Any<CancellationToken>())
            .Returns(new[] { existingRule });

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.BatchPercentage,
                10m, null, batchId, now.AddDays(1), now.AddDays(10), false),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.DoesNotContain(result.Value.Errors, e => e.Code == "discount.error.overlap");
    }

    [Fact]
    public async Task Handle_BatchRule_WhenDiscountBelowCostAndNotConfirmed_ReturnsBelowCostError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var batchId = Guid.NewGuid();
        var batch = MakeBatch(shop.Id, costPrice: 95m, salesPrice: 100m);

        _batchRepository.GetByIdWithItemAsync(batchId, shop.Id, Arg.Any<CancellationToken>())
            .Returns(batch);
        _discountRuleRepository.GetAllActiveByBatchAsync(shop.Id, batchId, Arg.Any<CancellationToken>())
            .Returns(Array.Empty<DiscountRule>());

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.BatchPercentage,
                20m, null, batchId, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Contains(result.Value.Errors, e => e.Code == "discount.error.below_cost_confirmation_required");
        Assert.Single(result.Value.BelowCostSample);
    }

    [Fact]
    public async Task Handle_BatchRule_ValidAboveCostNoOverlap_ReturnsCleanPreview()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var batchId = Guid.NewGuid();
        var batch = MakeBatch(shop.Id, costPrice: 80m, salesPrice: 100m);

        _batchRepository.GetByIdWithItemAsync(batchId, shop.Id, Arg.Any<CancellationToken>())
            .Returns(batch);
        _discountRuleRepository.GetAllActiveByBatchAsync(shop.Id, batchId, Arg.Any<CancellationToken>())
            .Returns(Array.Empty<DiscountRule>());

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.BatchPercentage,
                10m, null, batchId, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Empty(result.Value.Errors);
        Assert.Equal(1, result.Value.AffectedCount);
        var sample = Assert.Single(result.Value.AffectedSample);
        Assert.Empty(result.Value.BelowCostSample);
        Assert.NotNull(result.Value.SafeMaxPercentage);
        Assert.Equal(90m, sample.DiscountedPrice); // 100 * 0.9
    }

    [Fact]
    public async Task Handle_WhenUnknownRuleType_ReturnsValidationError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, (DiscountRuleType)999,
                10m, null, null, null, null, false),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Discount.UnsupportedRuleType", result.FirstError.Code);
    }

    [Fact]
    public async Task Handle_SaleThresholdRule_WhenThresholdAmountMissing_ReturnsThresholdError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.SaleThresholdPercentage,
                10m, null, null, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        var validationError = Assert.Single(result.Value.Errors);
        Assert.Equal("discount.error.threshold_required", validationError.Code);
    }

    [Fact]
    public async Task Handle_SaleThresholdRule_WhenThresholdAmountZero_ReturnsThresholdError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.SaleThresholdPercentage,
                10m, 0m, null, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        var validationError = Assert.Single(result.Value.Errors);
        Assert.Equal("discount.error.threshold_required", validationError.Code);
    }

    [Fact]
    public async Task Handle_SaleThresholdRule_WhenThresholdAmountProvided_ProceedsLikeSaleRule()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var membership = MakeMembership(shop.Id, user.Id);
        SetupAuthSuccess(user, shop, membership);

        var batch = MakeBatch(shop.Id, costPrice: 80m, salesPrice: 100m);
        _batchRepository.GetByShopAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(new[] { batch });

        var result = await CreateHandler().Handle(
            new PreviewDiscountRuleQuery(user.Id, shop.Id, DiscountRuleType.SaleThresholdPercentage,
                10m, 500m, null, null, null, false),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Empty(result.Value.Errors);
        Assert.Equal(1, result.Value.AffectedCount);
    }
}
