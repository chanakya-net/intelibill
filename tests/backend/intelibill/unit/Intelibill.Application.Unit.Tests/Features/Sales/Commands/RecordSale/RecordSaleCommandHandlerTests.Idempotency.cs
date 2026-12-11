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
    [Fact]
    public async Task HandleAsync_WhenIdempotencyKeyReused_ReturnsExistingSale()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var idempotencyKey = $"sale-{Guid.NewGuid():N}";
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id, idempotencyKey: idempotencyKey);
        var requestHash = RecordSaleIdempotencyHasher.ComputeHash(command);

        var lineInput = new SaleLineInput(
            shopId,
            SaleLineType.Goods,
            item.Id,
            batch.Id,
            ServiceId: null,
            LineName: item.Name,
            LineCode: item.Barcode,
            command.Items[0].Quantity,
            batch.CostPrice,
            batch.SalesPrice,
            batch.Mrp,
            batch.TaxRatePercent,
            batch.TaxIncluded,
            HasPriceMismatch: false);

        var sale = Sale.Record(
            shopId,
            actorId,
            idempotencyKey,
            requestHash,
            "INV-TEST-01",
            [lineInput],
            command.CustomerId,
            command.CustomerName,
            command.CustomerPhone,
            command.PaymentMethod,
            command.PaidAmount,
            command.DueAmount,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow)).Value;

        _saleRepository.GetByIdempotencyKeyAsync(shopId, actorId, idempotencyKey, Arg.Any<CancellationToken>())
            .Returns(sale);
        _itemRepository.GetByIdsAsync(shopId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([item]);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(sale.Id, result.Value.SaleId);
        var resultItem = Assert.Single(result.Value.Items);
        Assert.Equal(item.Name, resultItem.ItemName);
        await _saleLineValidator.DidNotReceive()
            .ValidateLinesAsync(
                Arg.Any<Guid>(),
                Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
                Arg.Any<List<string>>(),
                Arg.Any<CancellationToken>(),
                false,
                Arg.Any<SalesGstMode>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenIdempotencyKeyConflicts_ReturnsConflict()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var idempotencyKey = $"sale-{Guid.NewGuid():N}";
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id, idempotencyKey: idempotencyKey);

        var lineInput = new SaleLineInput(
            shopId,
            SaleLineType.Goods,
            item.Id,
            batch.Id,
            ServiceId: null,
            LineName: item.Name,
            LineCode: item.Barcode,
            command.Items[0].Quantity,
            batch.CostPrice,
            batch.SalesPrice,
            batch.Mrp,
            batch.TaxRatePercent,
            batch.TaxIncluded,
            HasPriceMismatch: false);

        var sale = Sale.Record(
            shopId,
            actorId,
            idempotencyKey,
            "DIFFERENT-HASH",
            "INV-TEST-02",
            [lineInput],
            command.CustomerId,
            command.CustomerName,
            command.CustomerPhone,
            command.PaymentMethod,
            command.PaidAmount,
            command.DueAmount,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow)).Value;

        _saleRepository.GetByIdempotencyKeyAsync(shopId, actorId, idempotencyKey, Arg.Any<CancellationToken>())
            .Returns(sale);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.IdempotencyConflict.Code, result.FirstError.Code);
        await _saleLineValidator.DidNotReceive()
            .ValidateLinesAsync(
                Arg.Any<Guid>(),
                Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
                Arg.Any<List<string>>(),
                Arg.Any<CancellationToken>(),
                false,
                Arg.Any<SalesGstMode>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ComputeHash_WhenCreditNoteRedemptionChanges_ProducesDifferentHash()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var batchId = Guid.NewGuid();

        var baseCommand = MakeCommand(shopId, actorId, inventoryBatchId: batchId) with
        {
            CreditNoteAppliedAmount = 100m,
            CreditNoteRedemptions = [new CreditNoteRedemptionCommand("CN-001", 100m)],
        };
        var changedCommand = baseCommand with
        {
            CreditNoteRedemptions = [new CreditNoteRedemptionCommand("CN-002", 100m)],
        };

        var baseHash = RecordSaleIdempotencyHasher.ComputeHash(baseCommand);
        var changedHash = RecordSaleIdempotencyHasher.ComputeHash(changedCommand);

        Assert.NotEqual(baseHash, changedHash);
    }

    [Fact]
    public async Task HandleAsync_WhenIdempotencyKeyReusedAndLineHsnCodeDiffers_ReturnsConflict()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var idempotencyKey = $"sale-{Guid.NewGuid():N}";
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id, idempotencyKey: idempotencyKey, hsnCode: "0902");
        var requestHash = RecordSaleIdempotencyHasher.ComputeHash(command);

        var lineInput = new SaleLineInput(
            shopId,
            SaleLineType.Goods,
            item.Id,
            batch.Id,
            ServiceId: null,
            LineName: item.Name,
            LineCode: item.Barcode,
            command.Items[0].Quantity,
            batch.CostPrice,
            batch.SalesPrice,
            batch.Mrp,
            batch.TaxRatePercent,
            batch.TaxIncluded,
            HasPriceMismatch: false,
            HsnCode: "0902");

        var sale = Sale.Record(
            shopId,
            actorId,
            idempotencyKey,
            requestHash,
            "INV-TEST-05",
            [lineInput],
            command.CustomerId,
            command.CustomerName,
            command.CustomerPhone,
            command.PaymentMethod,
            command.PaidAmount,
            command.DueAmount,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow)).Value;

        _saleRepository.GetByIdempotencyKeyAsync(shopId, actorId, idempotencyKey, Arg.Any<CancellationToken>())
            .Returns(sale);

        var changedLineCommand = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id, idempotencyKey: idempotencyKey, hsnCode: "0903");
        var result = await CreateHandler().HandleAsync(changedLineCommand, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.IdempotencyConflict.Code, result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_WhenSaveChangesThrowsAndSameHash_ReturnsExistingSale()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var idempotencyKey = $"sale-{Guid.NewGuid():N}";
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id, idempotencyKey: idempotencyKey);
        var requestHash = RecordSaleIdempotencyHasher.ComputeHash(command);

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

        var lineInput = new SaleLineInput(
            shopId,
            SaleLineType.Goods,
            item.Id,
            batch.Id,
            ServiceId: null,
            LineName: item.Name,
            LineCode: item.Barcode,
            command.Items[0].Quantity,
            batch.CostPrice,
            batch.SalesPrice,
            batch.Mrp,
            batch.TaxRatePercent,
            batch.TaxIncluded,
            HasPriceMismatch: false);

        var concurrentSale = Sale.Record(
            shopId,
            actorId,
            idempotencyKey,
            requestHash,
            "INV-TEST-03",
            [lineInput],
            command.CustomerId,
            command.CustomerName,
            command.CustomerPhone,
            command.PaymentMethod,
            command.PaidAmount,
            command.DueAmount,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow)).Value;

        _saleRepository.GetByIdempotencyKeyAsync(shopId, actorId, idempotencyKey, Arg.Any<CancellationToken>())
            .Returns((Sale?)null, (Sale?)null, concurrentSale);
        _itemRepository.GetByIdsAsync(shopId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([item]);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<int>(new DbUpdateException("Simulated failure")));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(concurrentSale.Id, result.Value.SaleId);
        var resultItem = Assert.Single(result.Value.Items);
        Assert.Equal(item.Name, resultItem.ItemName);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _saleRepository.Received(3).GetByIdempotencyKeyAsync(shopId, actorId, idempotencyKey, Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_WhenSaveChangesThrowsAndDifferentHash_ReturnsConflict()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var idempotencyKey = $"sale-{Guid.NewGuid():N}";
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id, idempotencyKey: idempotencyKey);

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

        var lineInput = new SaleLineInput(
            shopId,
            SaleLineType.Goods,
            item.Id,
            batch.Id,
            ServiceId: null,
            LineName: item.Name,
            LineCode: item.Barcode,
            command.Items[0].Quantity,
            batch.CostPrice,
            batch.SalesPrice,
            batch.Mrp,
            batch.TaxRatePercent,
            batch.TaxIncluded,
            HasPriceMismatch: false);

        var concurrentSale = Sale.Record(
            shopId,
            actorId,
            idempotencyKey,
            "DIFFERENT-HASH",
            "INV-TEST-04",
            [lineInput],
            command.CustomerId,
            command.CustomerName,
            command.CustomerPhone,
            command.PaymentMethod,
            command.PaidAmount,
            command.DueAmount,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow)).Value;

        _saleRepository.GetByIdempotencyKeyAsync(shopId, actorId, idempotencyKey, Arg.Any<CancellationToken>())
            .Returns((Sale?)null, (Sale?)null, concurrentSale);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<int>(new DbUpdateException("Simulated failure")));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.IdempotencyConflict.Code, result.FirstError.Code);
        await _itemRepository.DidNotReceive()
            .GetByIdsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenBarcodeNotFound_ReturnsError()
    {
        ErrorOr<SaleLineValidationResult> itemNotFound = Errors.Sale.ItemNotFound("BC-001");
        _saleLineValidator.ValidateLinesAsync(
            Arg.Any<Guid>(),
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(itemNotFound);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(MakeCommand(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Sale.ItemNotFound", result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenBatchNotFound_ReturnsError()
    {
        ErrorOr<SaleLineValidationResult> batchNotFound = Errors.Sale.BatchNotFound("BC-001", "B-01");
        _saleLineValidator.ValidateLinesAsync(
            Arg.Any<Guid>(),
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(batchNotFound);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(MakeCommand(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Sale.BatchNotFound", result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenInsufficientStock_ReturnsError()
    {
        ErrorOr<SaleLineValidationResult> insufficientStock = Errors.Sale.InsufficientStock("BC-001", "B-01");
        _saleLineValidator.ValidateLinesAsync(
            Arg.Any<Guid>(),
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(insufficientStock);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(MakeCommand(Guid.NewGuid(), Guid.NewGuid(), quantity: 5m), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Sale.InsufficientStock", result.FirstError.Code);
    }
}
