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
    public async Task HandleAsync_WhenRefundExceedsDiscountedMaxWithoutReason_ReturnsValidationError()
    {
        var fixture = ArrangeSale(ShopRole.Owner, itemDiscountAmount: 50m, saleDiscountAmount: 25m);

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund,
                approvedRefundAmount: 200m,
                lineNotes: null),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("SaleReturn.RefundOverrideReasonRequired", result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenRefundExceedsDiscountedMaxWithReason_RecordsReturn()
    {
        var fixture = ArrangeSale(ShopRole.Owner, itemDiscountAmount: 50m, saleDiscountAmount: 25m);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-OVERRIDE01");

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund,
                approvedRefundAmount: 200m,
                lineNotes: "Goodwill"),
            CancellationToken.None);

        Assert.False(result.IsError, string.Join(", ", result.Errors.Select(e => e.Code)));
        await _saleReturnRepository.Received(1).AddAsync(
            Arg.Is<SaleReturn>(r =>
                r.ReturnNumber == "RET-20260505-OVERRIDE01"
                && r.Items.Count == 1
                && r.Items[0].SaleItemId == fixture.SaleItem.Id
                && r.Items[0].ApprovedRefundAmount == 200m
                && r.Items[0].Notes == "Goodwill"),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ForStaff_ReturnsForbiddenAndDoesNotSave()
    {
        var fixture = ArrangeSale(ShopRole.Staff);

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.ReturnForbidden.Code, result.FirstError.Code);
        Assert.Equal(10m, fixture.Batch.Quantity);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ForWastageReturn_RecordsReturnWithoutRestockingOrStockTransaction()
    {
        var fixture = ArrangeSale(ShopRole.Owner);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-WASTE001");

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund,
                condition: SaleReturnCondition.Wastage,
                approvedRefundAmount: 50m,
                lineNotes: "Damaged after sale"),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(10m, fixture.Batch.Quantity);
        Assert.Equal(20m, fixture.Inventory.Quantity);
        _inventoryBatchRepository.DidNotReceive().Update(Arg.Any<InventoryBatch>());
        _inventoryRepository.DidNotReceive().Update(Arg.Any<Intelibill.Domain.Entities.Inventory>());
        await _stockTransactionRepository.DidNotReceive().AddAsync(
            Arg.Any<StockTransaction>(),
            Arg.Any<CancellationToken>());
        await _saleReturnRepository.Received(1).AddAsync(
            Arg.Is<SaleReturn>(r =>
                r.ReturnNumber == "RET-20260505-WASTE001"
                && r.TotalRefundAmount == 50m
                && r.Items.Count == 1
                && r.Items[0].Condition == SaleReturnCondition.Wastage
                && r.Items[0].OriginalCostPrice == 80m),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_ForServiceRefundOnly_RecordsReturnWithoutInventoryOrStockMovement()
#pragma warning restore CA1506
    {
        var fixture = ArrangeSale(ShopRole.Owner);
        var serviceItem = SaleItem.CreateService(
            fixture.Shop.Id,
            Guid.NewGuid(),
            lineName: "Consultation",
            lineCode: "SRV-001",
            quantity: 2m,
            costPrice: 0m,
            salesPrice: 150m,
            mrp: 0m,
            taxRatePercent: 0m,
            isPriceIncludingTax: true,
            hasPriceMismatch: false);
        var sale = TestSales.Create(
            fixture.Shop.Id,
            "INV-SRV-001",
            customerId: null,
            customerName: null,
            customerPhone: null,
            paymentMethod: PaymentMethod.Cash,
            DateTimeOffset.UtcNow,
            paidAmount: 300m,
            dueAmount: 0m,
            totalAmount: 300m,
            totalTaxAmount: 0m,
            [serviceItem]);
        _saleRepository.GetByIdAsync(sale.Id, fixture.Shop.Id, Arg.Any<CancellationToken>()).Returns(sale);
        _saleReturnRepository.GetBySaleAsync(fixture.Shop.Id, sale.Id, Arg.Any<CancellationToken>()).Returns([]);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-SERVICE1");

        var result = await CreateHandler().HandleAsync(
            new RecordSaleReturnCommand(
                fixture.User.Id,
                fixture.Shop.Id,
                sale.Id,
                ReturnPayoutDestination.Refund,
                DueReductionOverrideAmount: null,
                DueOverrideReason: null,
                Notes: "Service refund",
                CreditNoteExpiresAt: null,
                CreditNoteReason: null,
                Items: [new RecordSaleReturnItemCommand(
                    serviceItem.Id,
                    1m,
                    SaleLineType.Service,
                    null,
                    ApprovedRefundAmount: null,
                    Notes: "Not delivered")]),
            CancellationToken.None);

        Assert.False(result.IsError);
        _inventoryBatchRepository.DidNotReceive().Update(Arg.Any<InventoryBatch>());
        _inventoryRepository.DidNotReceive().Update(Arg.Any<Intelibill.Domain.Entities.Inventory>());
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _saleReturnRepository.Received(1).AddAsync(
            Arg.Is<SaleReturn>(r =>
                r.ReturnNumber == "RET-20260505-SERVICE1"
                && r.Items.Count == 1
                && r.Items[0].SaleItemId == serviceItem.Id
                && r.Items[0].Condition == null
                && r.Items[0].OriginalCostPrice == 0m
                && r.TotalRefundAmount == 150m
                && r.PayoutAmount == 150m),
            Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_ForMixedServiceAndGoodsReturn_RestocksGoodsAndSkipsServiceInventory()
#pragma warning restore CA1506
    {
        var fixture = ArrangeSale(ShopRole.Owner);
        var serviceItem = SaleItem.CreateService(
            fixture.Shop.Id,
            Guid.NewGuid(),
            lineName: "Delivery",
            lineCode: "SRV-DELIV",
            quantity: 1m,
            costPrice: 0m,
            salesPrice: 50m,
            mrp: 0m,
            taxRatePercent: 0m,
            isPriceIncludingTax: true,
            hasPriceMismatch: false);
        var sale = TestSales.Create(
            fixture.Shop.Id,
            "INV-MIX-01",
            customerId: null,
            customerName: null,
            customerPhone: null,
            paymentMethod: PaymentMethod.Cash,
            DateTimeOffset.UtcNow,
            paidAmount: 270m,
            dueAmount: 0m,
            totalAmount: 270m,
            totalTaxAmount: 20m,
            [fixture.SaleItem, serviceItem]);

        var result = await ProcessMixedServiceReturnAsync(fixture, serviceItem, sale);

        Assert.False(result.IsError, string.Join(", ", result.IsError ? result.Errors.Select(e => e.Code) : []));
        Assert.Equal(11m, fixture.Batch.Quantity);
        Assert.Equal(21m, fixture.Inventory.Quantity);
        await _stockTransactionRepository.Received(1).AddAsync(
            Arg.Is<StockTransaction>(t =>
                t.TransactionType == StockTransactionType.Ret
                && t.ItemId == fixture.SaleItem.ItemId
                && t.Quantity == 1m
                && t.ReferenceNumber == "RET-20260505-SRVMIX1"),
            Arg.Any<CancellationToken>());
        await _saleReturnRepository.Received(1).AddAsync(
            Arg.Is<SaleReturn>(r =>
                r.ReturnNumber == "RET-20260505-SRVMIX1"
                && r.Items.Count == 2
                && r.Items.Any(i => i.SaleItemId == fixture.SaleItem.Id && i.Condition == SaleReturnCondition.Restockable)
                && r.Items.Any(i => i.SaleItemId == serviceItem.Id && i.Condition == null && i.OriginalCostPrice == 0m)),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    private async Task<ErrorOr.ErrorOr<ErrorOr.Success>> ProcessMixedServiceReturnAsync(
        SaleReturnFixture fixture,
        SaleItem serviceItem,
        Sale sale)
    {
        _saleRepository.GetByIdAsync(sale.Id, fixture.Shop.Id, Arg.Any<CancellationToken>()).Returns(sale);
        _saleReturnRepository.GetBySaleAsync(fixture.Shop.Id, sale.Id, Arg.Any<CancellationToken>()).Returns([]);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-SRVMIX1");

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
                        1m,
                        SaleLineType.Goods,
                        SaleReturnCondition.Restockable,
                        ApprovedRefundAmount: null,
                        Notes: "Sealed"),
                    new RecordSaleReturnItemCommand(
                        serviceItem.Id,
                        1m,
                        SaleLineType.Service,
                        null,
                        ApprovedRefundAmount: null,
                        Notes: "Not delivered"),
                ]),
            CancellationToken.None);
        return result;
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_ForServiceRefundWithCustomerDue_IncludesServiceRefundInDueReductionMath()
#pragma warning restore CA1506
    {
        var user = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Shop", "Address", "City", "State", "560001", null, null, null);
        var customerId = Guid.NewGuid();
        var serviceItem = SaleItem.CreateService(
            shop.Id,
            Guid.NewGuid(),
            lineName: "Consultation",
            lineCode: "SRV-CONS",
            quantity: 2m,
            costPrice: 0m,
            salesPrice: 200m,
            mrp: 0m,
            taxRatePercent: 0m,
            isPriceIncludingTax: true,
            hasPriceMismatch: false);
        var sale = TestSales.Create(
            shop.Id,
            "INV-SRV-DUE",
            customerId,
            "Customer",
            customerPhone: null,
            paymentMethod: PaymentMethod.Credit,
            DateTimeOffset.UtcNow,
            paidAmount: 0m,
            dueAmount: 400m,
            totalAmount: 400m,
            totalTaxAmount: 0m,
            [serviceItem]);

        ArrangeServiceRefund(user, shop, customerId, sale);

        var result = await CreateHandler().HandleAsync(
            new RecordSaleReturnCommand(
                user.Id,
                shop.Id,
                sale.Id,
                ReturnPayoutDestination.Refund,
                DueReductionOverrideAmount: null,
                DueOverrideReason: null,
                Notes: "Refund",
                CreditNoteExpiresAt: null,
                CreditNoteReason: null,
                Items: [new RecordSaleReturnItemCommand(
                    serviceItem.Id,
                    1m,
                    SaleLineType.Service,
                    null,
                    ApprovedRefundAmount: null,
                    Notes: null)]),
            CancellationToken.None);

        Assert.False(result.IsError);
        _inventoryBatchRepository.DidNotReceive().Update(Arg.Any<InventoryBatch>());
        _inventoryRepository.DidNotReceive().Update(Arg.Any<Intelibill.Domain.Entities.Inventory>());
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _customerLedgerEntryRepository.Received(1).AddAsync(
            Arg.Is<CustomerLedgerEntry>(entry =>
                entry.CustomerId == customerId
                && entry.EntryType == CustomerLedgerEntryType.ReturnCredit
                && entry.Amount == 150m),
            Arg.Any<CancellationToken>());
        await _saleReturnRepository.Received(1).AddAsync(
            Arg.Is<SaleReturn>(r =>
                r.ReturnNumber == "RET-20260505-SRVDUE1"
                && r.TotalRefundAmount == 200m
                && r.DueReductionAmount == 150m
                && r.PayoutAmount == 50m
                && r.CustomerBalanceBefore == 150m
                && r.CustomerBalanceAfter == 0m),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    private void ArrangeServiceRefund(
        User user,
        Shop shop,
        Guid customerId,
        Sale sale)
    {
        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>())
            .Returns(ShopMembership.Create(shop.Id, user.Id, ShopRole.Owner, true));
        _shopRepository.GetActiveRoleAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(ShopRole.Owner);
        _saleRepository.GetByIdAsync(sale.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(sale);
        _saleReturnRepository.GetBySaleAsync(shop.Id, sale.Id, Arg.Any<CancellationToken>()).Returns([]);
        _customerLedgerEntryRepository.GetCustomerBalanceAsync(shop.Id, customerId, Arg.Any<CancellationToken>())
            .Returns(150m);
        _returnNumberGenerator.Generate(Arg.Any<DateOnly>()).Returns("RET-20260505-SRVDUE1");
    }
}
