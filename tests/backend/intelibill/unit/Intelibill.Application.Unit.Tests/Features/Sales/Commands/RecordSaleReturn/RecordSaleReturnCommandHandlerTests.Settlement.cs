using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Unit.Tests.Common;
using Intelibill.Application.Features.Tills;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.CreditNotes.Services;
using Intelibill.Application.Features.Sales.Commands.RecordSaleReturn;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.Returns;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Infrastructure.Services.Time;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Commands.RecordSaleReturn;

public sealed partial class RecordSaleReturnCommandHandlerTests
{
    [Fact]
    public async Task HandleAsync_WhenServiceLineHasCondition_ReturnsValidationError()
    {
        var fixture = ArrangeSale(ShopRole.Owner);
        var serviceItem = SaleItem.CreateService(
            fixture.Shop.Id,
            Guid.NewGuid(),
            lineName: "Repair",
            lineCode: "SRV-REP",
            quantity: 1m,
            costPrice: 0m,
            salesPrice: 100m,
            mrp: 0m,
            taxRatePercent: 0m,
            isPriceIncludingTax: true,
            hasPriceMismatch: false);
        var sale = TestSales.Create(
            fixture.Shop.Id,
            "INV-SRV-COND",
            customerId: null,
            customerName: null,
            customerPhone: null,
            paymentMethod: PaymentMethod.Cash,
            DateTimeOffset.UtcNow,
            paidAmount: 100m,
            dueAmount: 0m,
            totalAmount: 100m,
            totalTaxAmount: 0m,
            [serviceItem]);
        _saleRepository.GetByIdAsync(sale.Id, fixture.Shop.Id, Arg.Any<CancellationToken>()).Returns(sale);
        _saleReturnRepository.GetBySaleAsync(fixture.Shop.Id, sale.Id, Arg.Any<CancellationToken>()).Returns([]);

        var result = await CreateHandler().HandleAsync(
            new RecordSaleReturnCommand(
                fixture.User.Id,
                fixture.Shop.Id,
                sale.Id,
                ReturnPayoutDestination.Refund,
                DueReductionOverrideAmount: null,
                DueOverrideReason: null,
                Notes: null,
                CreditNoteExpiresAt: null,
                CreditNoteReason: null,
                Items: [new RecordSaleReturnItemCommand(
                    serviceItem.Id,
                    1m,
                    SaleLineType.Service,
                    SaleReturnCondition.Restockable,
                    ApprovedRefundAmount: null,
                    Notes: null)]),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("SaleReturn.ServiceRefundOnly", result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_ForMixedMultiLineReturn_RecordsOneHeaderWithIndependentLineEffects()
    {
        var fixture = ArrangeSale(ShopRole.Owner);
        var secondItemId = Guid.NewGuid();
        var secondBatch = InventoryBatch.Create(
            fixture.Shop.Id,
            secondItemId,
            "B-002",
            quantity: 3m,
            costPrice: 35m,
            mrp: 60m,
            salesPrice: 50m,
            taxRatePercent: 0m,
            taxIncluded: true,
            expiryDate: null,
            manufacturingDate: null,
            supplierId: null,
            fixture.User.Id).Value;
        var secondSaleItem = SaleItem.CreateGoods(
            fixture.Shop.Id,
            secondItemId,
            secondBatch.Id,
            lineName: "Item",
            lineCode: "BC-001",
            quantity: 2m,
            costPrice: 35m,
            salesPrice: 50m,
            mrp: 60m,
            taxRatePercent: 0m,
            isPriceIncludingTax: true,
            hasPriceMismatch: false);
        var sale = TestSales.Create(
            fixture.Shop.Id,
            "INV-002",
            customerId: null,
            customerName: null,
            customerPhone: null,
            paymentMethod: PaymentMethod.Cash,
            DateTimeOffset.UtcNow,
            paidAmount: 650m,
            dueAmount: 0m,
            totalAmount: 650m,
            totalTaxAmount: 50m,
            [fixture.SaleItem, secondSaleItem]);

        _saleRepository.GetByIdAsync(sale.Id, fixture.Shop.Id, Arg.Any<CancellationToken>()).Returns(sale);
        _saleReturnRepository.GetBySaleAsync(fixture.Shop.Id, sale.Id, Arg.Any<CancellationToken>()).Returns([]);
        _inventoryBatchRepository.GetByIdAsync(secondBatch.Id, Arg.Any<CancellationToken>()).Returns(secondBatch);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-MIXED01");

        var result = await ProcessMixedLinesAsync(fixture, secondSaleItem, sale);

        Assert.False(result.IsError);
        Assert.Equal(12m, fixture.Batch.Quantity);
        Assert.Equal(22m, fixture.Inventory.Quantity);
        Assert.Equal(3m, secondBatch.Quantity);
        await _stockTransactionRepository.Received(1).AddAsync(
            Arg.Is<StockTransaction>(t =>
                t.TransactionType == StockTransactionType.Ret
                && t.ItemId == fixture.SaleItem.ItemId
                && t.Quantity == 2m
                && t.ReferenceNumber == "RET-20260505-MIXED01"),
            Arg.Any<CancellationToken>());
        await _saleReturnRepository.Received(1).AddAsync(
            Arg.Is<SaleReturn>(r =>
                r.ReturnNumber == "RET-20260505-MIXED01"
                && r.Items.Count == 2
                && r.TotalRefundAmount == 245m
                && r.PayoutAmount == 245m
                && r.TotalTaxableAmount == 250m
                && r.TotalTaxAmount == 20m
                && r.Items.Any(
                    i => i.SaleItemId == fixture.SaleItem.Id
                        && i.Condition == SaleReturnCondition.Restockable && i.ApprovedRefundAmount == 220m)
                && r.Items.Any(
                    i => i.SaleItemId == secondSaleItem.Id && i.Condition == SaleReturnCondition.Wastage && i.ApprovedRefundAmount == 25m)),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }
#pragma warning restore CA1506

    private async Task<ErrorOr.ErrorOr<ErrorOr.Success>> ProcessMixedLinesAsync(
        SaleReturnFixture fixture,
        SaleItem secondSaleItem,
        Sale sale)
    {
        var result = await CreateHandler().HandleAsync(
            new RecordSaleReturnCommand(
                fixture.User.Id,
                fixture.Shop.Id,
                sale.Id,
                ReturnPayoutDestination.Refund,
                DueReductionOverrideAmount: null,
                DueOverrideReason: null,
                Notes: "Mixed return",
                CreditNoteExpiresAt: null,
                CreditNoteReason: null,
                Items: [
                    new RecordSaleReturnItemCommand(
                        fixture.SaleItem.Id,
                        2m,
                        SaleLineType.Goods,
                        SaleReturnCondition.Restockable,
                        ApprovedRefundAmount: null,
                        Notes: "Sealed"),
                    new RecordSaleReturnItemCommand(
                        secondSaleItem.Id,
                        1m,
                        SaleLineType.Goods,
                        SaleReturnCondition.Wastage,
                        ApprovedRefundAmount: 25m,
                        Notes: "Damaged"),
                ]),
            CancellationToken.None);
        return result;
    }

    [Fact]
    public async Task HandleAsync_WhenCustomerHasOutstandingDue_CreatesReturnCreditBeforePayout()
    {
        var fixture = ArrangeSale(ShopRole.Owner, dueAmount: 300m, hasCustomer: true);
        _customerLedgerEntryRepository.GetCustomerBalanceAsync(
            fixture.Shop.Id,
            fixture.Sale.CustomerId!.Value,
            Arg.Any<CancellationToken>())
            .Returns(100m);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-DUE001");

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund),
            CancellationToken.None);

        Assert.False(result.IsError);
        await _customerLedgerEntryRepository.Received(1).AddAsync(
            Arg.Is<CustomerLedgerEntry>(entry =>
                entry.CustomerId == fixture.Sale.CustomerId
                && entry.SaleId == fixture.Sale.Id
                && entry.EntryType == CustomerLedgerEntryType.ReturnCredit
                && entry.Amount == 100m),
            Arg.Any<CancellationToken>());
        await _saleReturnRepository.Received(1).AddAsync(
            Arg.Is<SaleReturn>(r =>
                r.DueReductionAmount == 100m
                && r.PayoutAmount == 120m
                && r.CustomerBalanceBefore == 100m
                && r.CustomerBalanceAfter == 0m),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenCustomerHasNoOutstandingDue_PaysOutWithoutReturnCredit()
    {
        var fixture = ArrangeSale(ShopRole.Owner, dueAmount: 0m, hasCustomer: true);
        _customerLedgerEntryRepository.GetCustomerBalanceAsync(
            fixture.Shop.Id,
            fixture.Sale.CustomerId!.Value,
            Arg.Any<CancellationToken>())
            .Returns(0m);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-PAID001");

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund),
            CancellationToken.None);

        Assert.False(result.IsError);
        await _customerLedgerEntryRepository.DidNotReceive().AddAsync(
            Arg.Any<CustomerLedgerEntry>(),
            Arg.Any<CancellationToken>());
        await _saleReturnRepository.Received(1).AddAsync(
            Arg.Is<SaleReturn>(r =>
                r.DueReductionAmount == 0m
                && r.PayoutAmount == 220m
                && r.CustomerBalanceBefore == 0m
                && r.CustomerBalanceAfter == 0m),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenDueOverridePaysOutWhileDueRemainsWithoutReason_ReturnsValidationError()
    {
        var fixture = ArrangeSale(ShopRole.Owner, dueAmount: 300m, hasCustomer: true);

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund,
                dueReductionOverrideAmount: 25m,
                dueOverrideReason: null),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.ReturnDueOverrideReasonRequired.Code, result.FirstError.Code);
        await _customerLedgerEntryRepository.DidNotReceive().AddAsync(
            Arg.Any<CustomerLedgerEntry>(),
            Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenDueOverridePaysOutWhileDueRemainsWithReason_RecordsSplit()
    {
        var fixture = ArrangeSale(ShopRole.Owner, dueAmount: 300m, hasCustomer: true);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-SPLIT01");

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund,
                dueReductionOverrideAmount: 25m,
                dueOverrideReason: "Customer needs cash refund"),
            CancellationToken.None);

        Assert.False(result.IsError);
        await _customerLedgerEntryRepository.Received(1).AddAsync(
            Arg.Is<CustomerLedgerEntry>(entry =>
                entry.EntryType == CustomerLedgerEntryType.ReturnCredit
                && entry.Amount == 25m),
            Arg.Any<CancellationToken>());
        await _saleReturnRepository.Received(1).AddAsync(
            Arg.Is<SaleReturn>(r =>
                r.DueReductionAmount == 25m
                && r.PayoutAmount == 195m
                && r.CustomerBalanceBefore == 300m
                && r.CustomerBalanceAfter == 275m),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenDueOverrideExceedsOutstandingDue_ReturnsValidationError()
    {
        var fixture = ArrangeSale(ShopRole.Owner, dueAmount: 100m, hasCustomer: true);

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund,
                dueReductionOverrideAmount: 150m,
                dueOverrideReason: "Too much"),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.ReturnDueReductionExceedsOutstandingDue.Code, result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenQuantityExceedsCurrentRemaining_ReturnsValidationError()
    {
        var fixture = ArrangeSale(ShopRole.Owner);
        var previousReturn = MakeSaleReturn(fixture.Shop.Id, fixture.Sale.Id, fixture.SaleItem.Id, quantity: 4m);
        _saleReturnRepository.GetBySaleAsync(fixture.Shop.Id, fixture.Sale.Id, Arg.Any<CancellationToken>())
            .Returns([previousReturn]);

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("SaleReturn.QuantityExceedsRemaining", result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}
