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
    public async Task HandleAsync_WhenValid_CreatesSaleAndDeductsStock()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01", 100m);
        var inventory = MakeInventory(shopId, item.Id, 100m);

        var command = MakeCommand(shopId, actorId);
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

        Assert.False(result.IsError);
        Assert.Equal("A/2627/000001", result.Value.InvoiceNumber);
        Assert.NotNull(result.Value.Document);
        Assert.Equal(InvoiceDocumentType.TaxInvoice, result.Value.Document!.DocumentType);
        Assert.Equal(result.Value.InvoiceNumber, result.Value.Document.Number);
        var resultItem = Assert.Single(result.Value.Items);
        Assert.Equal("Rice", resultItem.ItemName);
        Assert.Equal(95m, batch.Quantity);
        Assert.Equal(95m, inventory.Quantity);
        await _saleRepository.Received(1).AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _stockTransactionRepository.Received(1).AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ResponseCarriesTheItemUnitAndQuantityScale()
    {
        var shopId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01", 100m);
        var inventory = MakeInventory(shopId, item.Id, 100m);
        var command = MakeCommand(shopId, Guid.NewGuid(), quantity: 1m);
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

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("kg", result.Value.Items[0].Uom);
        Assert.Equal(3, result.Value.Items[0].QuantityScale);
    }

    [Fact]
    public async Task HandleAsync_AllocatesTheNumberInsideThePostingTransaction()
    {
        var (command, _, _) = ArrangeSingleLineSale();

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Received.InOrder(() =>
        {
            _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>());
            _saleRepository.LockIdempotencyKeyAsync(
                command.ShopId,
                command.ActorUserId,
                command.IdempotencyKey,
                Arg.Any<CancellationToken>());
            _licenceFence.EnterAsync(command.ShopId, LicenceAction.NewTrading, Arg.Any<CancellationToken>());
            _invoiceNumberAllocator.AllocateAsync(
                Arg.Is<InvoiceSeriesKey>(key => key.SeriesCode == "A" && key.SellerRegistrationKey == "29AAPFU0939F1ZR"),
                Arg.Any<CancellationToken>());
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
            _unitOfWork.CommitTransactionAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task HandleAsync_WhenTaxProfileNotDeclared_RefusesBeforeTakingANumber()
    {
        _shop = Shop.Create("Main Shop", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        var (command, batch, _) = ArrangeSingleLineSale();

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.Equal(Errors.Invoice.TaxProfileRequired.Code, result.FirstError.Code);
        await _unitOfWork.Received(1).RollbackTransactionAsync(Arg.Any<CancellationToken>());
        await _postingPeriods.DidNotReceive().AuthorizeForWriteAsync(Arg.Any<Guid>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>());
        await _invoiceNumberAllocator.DidNotReceive().AllocateAsync(Arg.Any<InvoiceSeriesKey>(), Arg.Any<CancellationToken>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        Assert.Equal(100m, batch.Quantity);
    }

    [Fact]
    public async Task HandleAsync_WhenCompositionSellerChargesTax_RollsBackWithoutPosting()
    {
        _shop = DeclaredShop(TaxRegime.Composition, "29AAPFU0939F1ZR");
        var (command, batch, _) = ArrangeSingleLineSale();

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.Equal(Errors.Invoice.CompositionCannotCollectTax.Code, result.FirstError.Code);
        await _unitOfWork.Received(1).RollbackTransactionAsync(Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        Assert.Equal(100m, batch.Quantity);
    }

    [Fact]
    public async Task HandleAsync_WhenSeriesBelongsToAnotherShop_ReturnsTheAllocatorError()
    {
        _invoiceNumberAllocator.AllocateAsync(Arg.Any<InvoiceSeriesKey>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<string>>(Errors.Invoice.SeriesRegisteredToAnotherShop));
        var (command, _, _) = ArrangeSingleLineSale();

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.Equal(Errors.Invoice.SeriesRegisteredToAnotherShop.Code, result.FirstError.Code);
        await _unitOfWork.Received(1).RollbackTransactionAsync(Arg.Any<CancellationToken>());
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WithInterstatePlaceOfSupply_IssuesIgst()
    {
        var (command, _, _) = ArrangeSingleLineSale();

        var result = await CreateHandler().HandleAsync(command with { PlaceOfSupplyStateCode = "33" }, CancellationToken.None);

        Assert.False(result.IsError);
        var document = result.Value.Document!;
        Assert.True(document.IsInterstate);
        Assert.Equal([TaxComponentKind.Igst], document.Totals.Components.Select(c => c.Kind));
        Assert.Equal(document.Totals.TotalTax, document.Totals.Components.Sum(c => c.Amount));
    }

    private (RecordSaleCommand Command, InventoryBatch Batch, Domain.Entities.Inventory Inventory) ArrangeSingleLineSale()
    {
        var shopId = _shop.Id;
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01", 100m);
        var inventory = MakeInventory(shopId, item.Id, 100m);
        var command = MakeCommand(shopId, Guid.NewGuid());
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
        return (command, batch, inventory);
    }

    [Fact]
    public async Task HandleAsync_WhenPurchaseTaxIncluded_UsesRecordedCostForPricingAndSaleItem()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01", costPrice: 118m, purchaseTaxIncluded: true);
        var inventory = MakeInventory(shopId, item.Id, 100m);
        var command = MakeCommand(shopId, actorId);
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

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        await _salePricingCalculator.Received(1).CalculateAsync(
            Arg.Is<SalePricingCalculationRequest>(request =>
                request.Lines.Count == 1
                && request.Lines[0].CostPrice == 118m),
            Arg.Any<CancellationToken>());
        await _saleRepository.Received(1).AddAsync(
            Arg.Is<Sale>(sale => sale.Items.Single().CostPrice == 118m),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenSingleCreditNoteRedemption_ReducesBalanceAndPersistsRedemption()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var creditNote = CreditNote.Issue(shopId, Guid.NewGuid(), 500m, "Return", "CN-001", null).Value;

        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id) with
        {
            PaidAmount = 490m,
            CreditNoteAppliedAmount = 100m,
            CreditNoteRedemptions = [new CreditNoteRedemptionCommand(creditNote.Code, 100m)],
        };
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
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, creditNote.Code, Arg.Any<CancellationToken>())
            .Returns(creditNote);

        Sale? capturedSale = null;
        await _saleRepository.AddAsync(Arg.Do<Sale>(sale => capturedSale = sale), Arg.Any<CancellationToken>());

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(capturedSale);
        Assert.Equal(100m, capturedSale!.CreditNoteAppliedAmount);
        Assert.Equal(400m, creditNote.AvailableBalance);
        Assert.Single(creditNote.Redemptions);
        await _creditNoteRepository.Received(1).AddRedemptionAsync(Arg.Any<CreditNoteRedemption>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCreditNoteAppliedAmountHasNoRedemption_ReturnsValidationError()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);

        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id) with
        {
            PaidAmount = 68m,
            CreditNoteAppliedAmount = 50m,
        };
        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult([line], new Dictionary<Guid, string> { { item.Id, item.Name } }));

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.CreditNoteRedemptionsSplitMismatch.Code, result.FirstError.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _creditNoteRepository.DidNotReceive().GetByCodeForUpdateWithRedemptionsAsync(
            Arg.Any<Guid>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
        await _creditNoteRepository.DidNotReceive().AddRedemptionAsync(Arg.Any<CreditNoteRedemption>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenMultipleCreditNoteRedemptions_RedeemsAllNotes()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id) with
        {
            PaidAmount = 490m,
            CreditNoteAppliedAmount = 100m,
            CreditNoteRedemptions =
            [
                new CreditNoteRedemptionCommand("CN-001", 50m),
                new CreditNoteRedemptionCommand("CN-002", 50m),
            ],
        };

        var line = new ValidatedSaleLine(command.Items[0], item, batch, inventory, false);
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(new SaleLineValidationResult([line], new Dictionary<Guid, string> { { item.Id, item.Name } }));
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, "CN-001", Arg.Any<CancellationToken>())
            .Returns(CreditNote.Issue(shopId, Guid.NewGuid(), 50m, "Return", "CN-001", null).Value);
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, "CN-002", Arg.Any<CancellationToken>())
            .Returns(CreditNote.Issue(shopId, Guid.NewGuid(), 50m, "Return", "CN-002", null).Value);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(100m, result.Value.CreditNoteAppliedAmount);
        Assert.Equal(2, result.Value.CreditNoteRedemptions.Count);
        await _creditNoteRepository.Received(2).AddRedemptionAsync(Arg.Any<CreditNoteRedemption>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCreditNoteBalanceInsufficient_ReturnsError()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var creditNote = CreditNote.Issue(shopId, Guid.NewGuid(), 50m, "Return", "CN-001", null).Value;

        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id) with
        {
            PaidAmount = 490m,
            CreditNoteAppliedAmount = 100m,
            CreditNoteRedemptions = [new CreditNoteRedemptionCommand(creditNote.Code, 100m)],
        };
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
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, creditNote.Code, Arg.Any<CancellationToken>())
            .Returns(creditNote);

        var result = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("CreditNote.InsufficientBalance", result.FirstError.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCreditNoteExpiredOrVoided_ReturnsError()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01");
        var inventory = MakeInventory(shopId, item.Id);
        var expiredCreditNote = CreditNote.Issue(shopId, Guid.NewGuid(), 100m, "Return", "CN-EX", DateTimeOffset.UtcNow.AddDays(-1)).Value;
        var voidedCreditNote = CreditNote.Issue(shopId, Guid.NewGuid(), 100m, "Return", "CN-VO", null).Value;
        voidedCreditNote.Void("voided", DateTimeOffset.UtcNow);

        var command = MakeCommand(shopId, actorId, inventoryBatchId: batch.Id) with
        {
            PaidAmount = 490m,
            CreditNoteAppliedAmount = 100m,
            CreditNoteRedemptions = [new CreditNoteRedemptionCommand(expiredCreditNote.Code, 100m)],
        };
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

        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, expiredCreditNote.Code, Arg.Any<CancellationToken>())
            .Returns(expiredCreditNote);

        var expiredResult = await CreateHandler().HandleAsync(command, CancellationToken.None);

        Assert.True(expiredResult.IsError);
        Assert.Equal("CreditNote.ExpiredCannotRedeem", expiredResult.FirstError.Code);

        var voidCommand = command with
        {
            CreditNoteRedemptions = [new CreditNoteRedemptionCommand(voidedCreditNote.Code, 100m)],
        };
        _creditNoteRepository.GetByCodeForUpdateWithRedemptionsAsync(shopId, voidedCreditNote.Code, Arg.Any<CancellationToken>())
            .Returns(voidedCreditNote);

        var voidResult = await CreateHandler().HandleAsync(voidCommand, CancellationToken.None);

        Assert.True(voidResult.IsError);
        Assert.Equal("CreditNote.VoidedCannotRedeem", voidResult.FirstError.Code);
        await _saleRepository.DidNotReceive().AddAsync(Arg.Any<Sale>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}
