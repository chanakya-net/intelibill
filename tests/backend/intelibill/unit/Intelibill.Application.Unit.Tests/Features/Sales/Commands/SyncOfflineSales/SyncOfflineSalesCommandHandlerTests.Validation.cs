using Intelibill.Application.Unit.Tests.Infrastructure;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Application.Features.Expiry;
using System.Globalization;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Services.Time;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Commands.SyncOfflineSales;

public partial class SyncOfflineSalesCommandHandlerTests
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_WhenOfflineLineFractionsAWholeUnitItem_FailsWithQuantityPrecisionExceeded()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var item = Item.Create(shopId, "Rice", "desc", "PCS", "BC-001", true, Guid.NewGuid());
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var sale = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            paidAmount: 59m,
            items: [CreateLine(batch.Id, quantity: 0.5m)]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);

        var itemRepository = Substitute.For<IItemRepository>();
        var batchRepository = Substitute.For<IInventoryBatchRepository>();
        var inventoryRepository = Substitute.For<IInventoryRepository>();
        batchRepository.GetByIdWithItemAsync(batch.Id, shopId, Arg.Any<CancellationToken>()).Returns(batch);
        itemRepository.GetByIdsAsync(shopId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns([item]);
        inventoryRepository.GetByItemIdsAsync(shopId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns([inventory]);
        var realValidator = new SaleLineValidator(itemRepository, batchRepository, inventoryRepository);
        _saleLineValidator.ValidateLinesAsync(
                shopId,
                Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
                Arg.Any<List<string>>(),
                Arg.Any<CancellationToken>(),
                Arg.Any<bool>())
            .Returns(call => realValidator.ValidateLinesAsync(
                call.ArgAt<Guid>(0),
                call.ArgAt<IReadOnlyList<RecordSaleItemCommand>>(1),
                call.ArgAt<List<string>>(2),
                call.ArgAt<CancellationToken>(3),
                call.ArgAt<bool>(4)));
        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("failed", syncResult.Status);
        Assert.Contains(syncResult.Errors, error => error.Code == "Sale.QuantityPrecisionExceeded");
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenOfflineLineAmountIsNegative_ReturnsFailedResult()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var sale = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            items: [CreateLine(batch.Id) with { ItemDiscountAmount = -1m }]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("failed", syncResult.Status);
        Assert.Contains(syncResult.Errors, error => error.Code == Errors.Sale.OfflineLineAmountsInvalid.Code);
        await _saleLineValidator.DidNotReceive()
            .ValidateLinesAsync(
                Arg.Any<Guid>(),
                Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
                Arg.Any<List<string>>(),
                Arg.Any<CancellationToken>(),
                Arg.Any<bool>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_WhenStockIsShort_CreatesSaleConsumesAvailableAndPersistsStockVariance()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id, quantity: 1m);
        var inventory = CreateInventory(shopId, item.Id, quantity: 1m);
        var sale = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            paidAmount: 354m,
            items: [CreateLine(batch.Id, quantity: 3m)]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("SyncedWithWarnings", syncResult.Status);
        Assert.Contains(syncResult.Warnings, warning => warning.Contains("stock", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0m, batch.Quantity);
        Assert.Equal(0m, inventory.Quantity);
        await _stockTransactionRepository.Received(1).AddAsync(
            Arg.Is<StockTransaction>(tx => tx.Quantity == -1m),
            Arg.Any<CancellationToken>());
        await _saleRepository.Received(1).AddAsync(
            Arg.Is<Sale>(s => s.Items.Single().Quantity == 3m),
            Arg.Any<CancellationToken>());
        await _reconciliationIssueRepository.Received(1).AddAsync(
            Arg.Is<ReconciliationIssue>(issue =>
                issue.ShopId == shopId
                && issue.ClientSaleId == sale.ClientSaleId
                && issue.DeviceId == deviceId
                && issue.IssueType == ReconciliationIssueType.StockVariance
                && issue.PrintedQuantity == 3m
                && issue.AvailableQuantity == 1m
                && issue.ConsumedQuantity == 1m
                && !issue.IsResolved),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCustomerInactive_CreatesSaleWithWarningAndCustomerVarianceIssue()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var customer = Customer.Create(shopId, "Current Name", "+910000000000", null, isActive: false);
        var sale = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            customerId: customer.Id,
            customerPhone: "+919876543210",
            items: [CreateLine(batch.Id)]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));
        _customerResolver.ResolveAsync(shopId, customer.Id, sale.CustomerPhone, false, PaymentMethod.Cash, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Customer?>>(customer));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("SyncedWithWarnings", syncResult.Status);
        Assert.Contains(syncResult.Warnings, warning => warning.Contains("customer", StringComparison.OrdinalIgnoreCase));
        await _saleRepository.Received(1).AddAsync(
            Arg.Is<Sale>(s => s.CustomerId == customer.Id && s.CustomerName == sale.CustomerName && s.CustomerPhone == sale.CustomerPhone),
            Arg.Any<CancellationToken>());
        await _reconciliationIssueRepository.Received().AddAsync(
            Arg.Is<ReconciliationIssue>(issue =>
                issue.IssueType == ReconciliationIssueType.CustomerVariance
                && issue.ClientSaleId == sale.ClientSaleId
                && !issue.IsResolved),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenFrozenSaleIsBelowCost_PreservesIssuedAmountsAndFilesReview()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var sale = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            paidAmount: 413m,
            items: [CreateLine(
                batch.Id) with {
                    CostPrice = 400m,
                    SalesPrice = 350m,
                    TotalAmount = 413m,
                    PreTaxAmountBeforeDiscount = 350m,
                    TaxableAmount = 350m,
                    TaxAmount = 63m }]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("SyncedWithWarnings", syncResult.Status);
        await _saleRepository.Received(1).AddAsync(
            Arg.Is<Sale>(s => s.Items.Single().SalesPrice == 350m && s.TotalAmount == 413m),
            Arg.Any<CancellationToken>());
        await _reconciliationIssueRepository.Received().AddAsync(
            Arg.Is<ReconciliationIssue>(issue => issue.Code == "offline_sync.below_recorded_cost"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenPricingDiffers_CreatesSaleWithPricingVarianceIssue()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var sale = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            paidAmount: 413m,
            items: [CreateLine(
                batch.Id) with {
                    SalesPrice = 350m,
                    TotalAmount = 413m,
                    PreTaxAmountBeforeDiscount = 350m,
                    TaxableAmount = 350m,
                    TaxAmount = 63m }]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("SyncedWithWarnings", syncResult.Status);
        await _saleRepository.Received(1).AddAsync(
            Arg.Is<Sale>(s => s.Items.Single().SalesPrice == 350m && s.TotalAmount == 413m),
            Arg.Any<CancellationToken>());
        await _reconciliationIssueRepository.Received(1).AddAsync(
            Arg.Is<ReconciliationIssue>(issue => issue.IssueType == ReconciliationIssueType.PricingVariance),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenValidatorEmitsWarningOnlyVariance_PersistsValidationIssue()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var sale = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            items: [CreateLine(batch.Id) with { ItemName = "Printed Rice" }]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("SyncedWithWarnings", syncResult.Status);
        Assert.Contains(syncResult.Warnings, warning => warning.Contains("Item name mismatch", StringComparison.Ordinal));
        await _saleRepository.Received(1).AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _reconciliationIssueRepository.Received(1).AddAsync(
            Arg.Is<ReconciliationIssue>(issue =>
                issue.IssueType == ReconciliationIssueType.ValidationConflict
                && issue.Code == "offline_sync.validation_variance"
                && issue.ClientSaleId == sale.ClientSaleId
                && issue.SaleId.HasValue
                && !issue.IsResolved),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenDiscountRuleChanged_CreatesSaleWithDiscountVarianceIssue()
    {
        var shopId = Guid.NewGuid();
        var actorId = ActorId;
        var deviceId = "device-1";
        var item = CreateItem(shopId);
        var batch = CreateBatch(shopId, item.Id);
        var inventory = CreateInventory(shopId, item.Id);
        var configuredRuleId = Guid.NewGuid();
        var sale = CreateSale(
            $"offline-{Guid.NewGuid():N}",
            paidAmount: 106.2m,
            items:
            [
                CreateLine(batch.Id) with
                {
                    ConfiguredBatchRuleId = configuredRuleId,
                    ConfiguredBatchRulePercentage = 10m,
                    ItemDiscountAmount = 10m,
                    TaxableAmount = 90m,
                    TaxAmount = 16.2m,
                    TotalAmount = 106.2m,
                },
            ]);
        var command = new SyncOfflineSalesCommand(actorId, shopId, deviceId, [sale]);

        _userRepository.GetByIdWithDetailsAsync(actorId, Arg.Any<CancellationToken>())
            .Returns(CreateMemberUser(shopId));
        StubLeases(shopId, deviceId, CreateLease(shopId, deviceId));
        _discountRuleRepository.GetActiveByShopAsync(shopId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns([]);
        SetupSuccessfulLineValidation(_saleLineValidator, shopId, item, batch, inventory);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        var syncResult = Assert.Single(result.Value.Results);
        Assert.Equal("SyncedWithWarnings", syncResult.Status);
        await _saleRepository.Received(1).AddAsync(
            Arg.Is<Sale>(s => s.Items.Single().ConfiguredBatchRuleId == configuredRuleId && s.TotalAmount == 106.2m),
            Arg.Any<CancellationToken>());
        await _reconciliationIssueRepository.Received(1).AddAsync(
            Arg.Is<ReconciliationIssue>(issue => issue.IssueType == ReconciliationIssueType.DiscountVariance),
            Arg.Any<CancellationToken>());
    }
}
