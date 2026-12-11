using Intelibill.Application.Unit.Tests.Infrastructure;
using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Features.Tills;
using System.Text.Json;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Customers.Services;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.Pricing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Update;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Infrastructure.Services.Time;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Commands.RecordSale;

public partial class RecordSaleCommandHandlerTests
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_WithMultipleItems_CallsSaveChangesOnce()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item1 = MakeItem(shopId, "BC-001", "Rice");
        var item2 = MakeItem(shopId, "BC-002", "Dal", hsnCode: "0713");
        var batch1 = MakeBatch(shopId, item1.Id, "B-01");
        var batch2 = MakeBatch(shopId, item2.Id, "B-02");
        var inv1 = MakeInventory(shopId, item1.Id);
        var inv2 = MakeInventory(shopId, item2.Id);

        var command = new RecordSaleCommand(
            TestSession(actorId, shopId),
            $"sale-{Guid.NewGuid():N}",
            null,
            null,
            null,
            PaymentMethod.UPI,
            905m,
            0m,
            [new RecordSaleItemCommand("BC-001", "B-01", "Rice", 5m, 80m, 100m, 120m, 18m, false, batch1.Id, HsnCode: "1006"),
             new RecordSaleItemCommand("BC-002", "B-02", "Dal", 3m, 60m, 80m, 100m, 5m, false, batch2.Id, HsnCode: "0713")]);

        var line1 = new ValidatedSaleLine(command.Items[0], item1, batch1, inv1, false);
        var line2 = new ValidatedSaleLine(command.Items[1], item2, batch2, inv2, false);

        var itemNameById = new Dictionary<Guid, string> { { item1.Id, "Rice" }, { item2.Id, "Dal" } };
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult((List<ValidatedSaleLine>)[line1, line2], itemNameById));

        var handler = CreateHandler();
        var result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(2, result.Value.Items.Count);
        await _stockTransactionRepository.Received(2).AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _saleRepository.Received(1).AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenNoRegisteredCustomer_SavesGuestNameAndPhone()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = new RecordSaleCommand(
            TestSession(actorId, shopId),
            $"sale-{Guid.NewGuid():N}",
            null,
            "Guest Raj",
            "+919999999999",
            PaymentMethod.Cash,
            590m,
            0m,
            [new RecordSaleItemCommand("BC-001", "B-01", "Rice", 5m, 80m, 100m, 120m, 18m, false, batch.Id, HsnCode: "1006")]);
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(
                new SaleLineValidationResult(
                    (List<ValidatedSaleLine>)[line],
                    new Dictionary<Guid, string> { { item.Id, item.Name } }));

        Sale? capturedSale = null;
        await _saleRepository.AddAsync(Arg.Do<Sale>(s => capturedSale = s), Arg.Any<CancellationToken>());

        var handler = CreateHandler();
        var result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(capturedSale);
        Assert.Equal("Guest Raj", capturedSale!.CustomerName);
        Assert.Equal("+919999999999", capturedSale!.CustomerPhone);
    }

    [Fact]
    public async Task HandleAsync_WhenSecondLineBatchHasInsufficientStock_ReturnsErrorWithoutSaving()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();

        var item1 = MakeItem(shopId, "BC-001", "Rice");
        var item2 = MakeItem(shopId, "BC-002", "Dal", hsnCode: "0713");
        var batch1 = MakeBatch(shopId, item1.Id, "B-01", quantity: 100m);
        var batch2 = MakeBatch(shopId, item2.Id, "B-02", quantity: 1m);
        var inv1 = MakeInventory(shopId, item1.Id);
        var inv2 = MakeInventory(shopId, item2.Id);

        var command = new RecordSaleCommand(
            TestSession(actorId, shopId),
            $"sale-{Guid.NewGuid():N}",
            null,
            "Guest",
            "+911111111111",
            PaymentMethod.Cash,
            905m,
            0m,
            [
                new RecordSaleItemCommand("BC-001", "B-01", "Rice", 5m, 80m, 100m, 120m, 18m, false, batch1.Id, HsnCode: "1006"),
                new RecordSaleItemCommand("BC-002", "B-02", "Dal", 3m, 60m, 80m, 100m, 5m, false, batch2.Id, HsnCode: "0713"),
            ]);

        var line1 = new ValidatedSaleLine(command.Items[0], item1, batch1, inv1, false);
        var line2 = new ValidatedSaleLine(command.Items[1], item2, batch2, inv2, false);
        var itemNameById = new Dictionary<Guid, string> { { item1.Id, "Rice" }, { item2.Id, "Dal" } };

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult((List<ValidatedSaleLine>)[line1, line2], itemNameById));

        var handler = CreateHandler();
        var result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("InventoryBatch.InsufficientStock", result.FirstError.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_WhenCustomerResolutionFails_ReturnsErrorWithoutSaving()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);

        var command = new RecordSaleCommand(
            TestSession(actorId, shopId),
            $"sale-{Guid.NewGuid():N}",
            null,
            "Walk In",
            "+919999999999",
            PaymentMethod.Credit,
            78m,
            40m,
            [new RecordSaleItemCommand("BC-001", "B-01", "Rice", 1m, 80m, 100m, 120m, 18m, false, batch.Id, HsnCode: "1006")]);
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        var itemNameById = new Dictionary<Guid, string> { { item.Id, item.Name } };

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult((List<ValidatedSaleLine>)[line], itemNameById));

        _customerResolver.ResolveAsync(
            shopId,
            command.CustomerId,
            command.CustomerPhone,
            true,
            PaymentMethod.Credit,
            Arg.Any<CancellationToken>())
            .Returns(Errors.Sale.CreditCustomerNotFound);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.CreditCustomerNotFound.Code, result.FirstError.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenPaidAndDueMismatch_DoesNotSaveChanges()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);

        // qty=1, price=100, tax=18% exclusive → total=118, but PaidAmount=999 → mismatch
        var command = new RecordSaleCommand(TestSession(actorId, shopId), $"sale-{Guid.NewGuid():N}", null, "Ravi", "+919876543210",
            PaymentMethod.Cash, PaidAmount: 999m, DueAmount: 0m,
            [new RecordSaleItemCommand("BC-001", "B-01", "Rice", 1m, 80m, 100m, 120m, 18m, false, batch.Id, HsnCode: "1006")]);
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        var itemNameById = new Dictionary<Guid, string> { { item.Id, item.Name } };

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult((List<ValidatedSaleLine>)[line], itemNameById));

        var handler = CreateHandler();
        var result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.PaidAndDueAmountMismatch.Code, result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_WhenCreditSaleWithResolvedCustomer_CreatesSaleAndLedgerEntry()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var customer = Customer.Create(shopId, "Reg User", "+911234567890", null, true);
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);

        // qty=1, price=100, tax=18% → total=118, paidAmount=78, dueAmount=40
        var command = new RecordSaleCommand(TestSession(actorId, shopId), $"sale-{Guid.NewGuid():N}", customer.Id, null, null,
            PaymentMethod.Credit, PaidAmount: 78m, DueAmount: 40m,
            [new RecordSaleItemCommand("BC-001", "B-01", "Rice", 1m, 80m, 100m, 120m, 18m, false, batch.Id, HsnCode: "1006")]);
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(
                new SaleLineValidationResult(
                    (List<ValidatedSaleLine>)[line],
                    new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _customerResolver.ResolveAsync(shopId, customer.Id, null, true, PaymentMethod.Credit, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Customer?>>(customer));

        var handler = CreateHandler();
        var result = await handler.HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        await _saleRepository.Received(1).AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _customerLedgerEntryRepository.Received(1).AddAsync(Arg.Any<CustomerLedgerEntry>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenPricingFailsBelowCost_DoesNotMutateOrSave()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = MakeCommand(shopId, actorId);
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult([line], new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _salePricingCalculator.CalculateAsync(Arg.Any<SalePricingCalculationRequest>(), Arg.Any<CancellationToken>())
            .Returns(Errors.Sale.LineWouldBeBelowCost(batch.Id));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.LineWouldBeBelowCost(batch.Id).Code, result.FirstError.Code);
        Assert.Equal(100m, batch.Quantity);
        Assert.Equal(100m, inventory.Quantity);
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_PersistsConfiguredAndOverrideDiscountSnapshots()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = MakeCommand(shopId, actorId) with
        {
            SaleDiscount = new Intelibill.Domain.ValueObjects.InstantDiscount(
                Intelibill.Domain.ValueObjects.InstantDiscountType.Percentage,
                10m),
            Items = [MakeCommand(shopId, actorId, inventoryBatchId: batch.Id).Items[0] with
            {
                ItemDiscount = new Intelibill.Domain.ValueObjects.InstantDiscount(
                    Intelibill.Domain.ValueObjects.InstantDiscountType.Flat,
                    2m),
            }],
            PaidAmount = 106.2m,
        };
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        var configuredRuleId = Guid.NewGuid();
        var batchRuleId = Guid.NewGuid();

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult([line], new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _salePricingCalculator.CalculateAsync(Arg.Any<SalePricingCalculationRequest>(), Arg.Any<CancellationToken>())
            .Returns(new SalePricingCalculationResult(
                [
                    new SalePricingLineCalculation(
                        batch.Id,
                        1m,
                        80m,
                        100m,
                        18m,
                        false,
                        100m,
                        2m,
                        8m,
                        90m,
                        16.2m,
                        106.2m,
                        10m,
                        10m,
                        batchRuleId,
                        5m),
                ],
                100m, 90m, 16.2m, 10m, 106.2m,
                new SalePricingConfiguredSaleRule(configuredRuleId, DiscountRuleType.SalePercentage, 8m, null),
                []));

        Sale? capturedSale = null;
        await _saleRepository.AddAsync(Arg.Do<Sale>(s => capturedSale = s), Arg.Any<CancellationToken>());

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(capturedSale);
        Assert.Equal(configuredRuleId, capturedSale!.ConfiguredSaleRuleId);
        Assert.Equal(Intelibill.Domain.ValueObjects.InstantDiscountType.Percentage, capturedSale.SaleDiscountOverrideType);
        var capturedItem = Assert.Single(capturedSale.Items);
        Assert.Equal(batchRuleId, capturedItem.ConfiguredBatchRuleId);
        Assert.Equal(Intelibill.Domain.ValueObjects.InstantDiscountType.Flat, capturedItem.ItemDiscountOverrideType);
        Assert.Equal(2m, capturedItem.ItemDiscountOverrideValue);
    }
}
