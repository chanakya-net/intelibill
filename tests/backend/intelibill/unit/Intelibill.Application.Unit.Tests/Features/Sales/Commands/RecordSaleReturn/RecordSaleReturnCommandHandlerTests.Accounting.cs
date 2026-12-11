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

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed partial class RecordSaleReturnCommandHandlerTests
#pragma warning restore CA1506
{
    [Fact]
    public async Task RecordReturn_PostsBalancedSnapshot_WithExternalRefundLeg()
    {
        var fixture = ArrangeSale(ShopRole.Owner);
        var saved = CaptureSavedReturn();

        var result = await CreateHandler().HandleAsync(
            Command(fixture.User.Id, fixture.Shop.Id, fixture.Sale.Id, fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund, approvedRefundAmount: 100m, lineNotes: "Opened box"),
            CancellationToken.None);

        Assert.False(result.IsError);
        var saleReturn = saved();
        Assert.Equal(ReturnAccountingStatus.Balanced, saleReturn.AccountingStatus);
        Assert.Equal("proportional-line-tax/1", saleReturn.AccountingPolicyVersion);
        Assert.Equal(220m, saleReturn.OriginalReturnedGross);
        Assert.Equal(90.91m, saleReturn.AdjustmentTaxableAmount);
        Assert.Equal(9.09m, saleReturn.AdjustmentTaxAmount);
        Assert.Equal(0m, saleReturn.AdjustmentNonTaxAmount);

        var item = Assert.Single(saleReturn.Items);
        Assert.Equal(200m, item.TaxableAmount);
        Assert.Equal(20m, item.TaxAmount);
        Assert.Equal(90.91m, item.AdjustmentTaxableAmount);
        Assert.Equal(9.09m, item.AdjustmentTaxAmount);

        var settlement = Assert.Single(saleReturn.Settlements);
        Assert.Equal(ReturnSettlementKind.ExternalRefund, settlement.Kind);
        Assert.Equal(100m, settlement.Amount);
        Assert.Null(settlement.CreditNoteId);
    }

    [Fact]
    public async Task RecordReturn_MixedDueAndCreditNote_PostsBothLegsWithReferences()
    {
        var fixture = ArrangeSale(ShopRole.Owner, dueAmount: 300m, hasCustomer: true);
        _customerLedgerEntryRepository.GetCustomerBalanceAsync(
            fixture.Shop.Id,
            fixture.Sale.CustomerId!.Value,
            Arg.Any<CancellationToken>())
            .Returns(100m);
        _creditNoteCodeGenerator.GenerateAsync(
            fixture.Shop.Id,
            Arg.Any<DateOnly>(),
            Arg.Any<CancellationToken>()).Returns("CN-20261103-MIX001");
        CustomerLedgerEntry? ledgerEntry = null;
        _customerLedgerEntryRepository.AddAsync(Arg.Any<CustomerLedgerEntry>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask)
            .AndDoes(x => ledgerEntry = x.ArgAt<CustomerLedgerEntry>(0));
        CreditNote? creditNote = null;
        _creditNoteRepository.AddAsync(Arg.Any<CreditNote>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask)
            .AndDoes(x => creditNote = x.ArgAt<CreditNote>(0));
        var saved = CaptureSavedReturn();

        var result = await CreateHandler().HandleAsync(
            Command(fixture.User.Id, fixture.Shop.Id, fixture.Sale.Id, fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.CreditNote),
            CancellationToken.None);

        Assert.False(result.IsError);
        var saleReturn = saved();
        Assert.Collection(
            saleReturn.Settlements,
            receivable =>
            {
                Assert.Equal(ReturnSettlementKind.ReceivableReduction, receivable.Kind);
                Assert.Equal(100m, receivable.Amount);
                Assert.Equal(fixture.Sale.CustomerId, receivable.CustomerId);
                Assert.Equal(ledgerEntry!.Id, receivable.CustomerLedgerEntryId);
            },
            storeCredit =>
            {
                Assert.Equal(ReturnSettlementKind.StoreCreditIssued, storeCredit.Kind);
                Assert.Equal(120m, storeCredit.Amount);
                Assert.Equal(creditNote!.Id, storeCredit.CreditNoteId);
            });
        Assert.Equal(200m, saleReturn.AdjustmentTaxableAmount);
        Assert.Equal(20m, saleReturn.AdjustmentTaxAmount);
    }

    [Fact]
    public async Task RecordReturn_AllDue_PostsSingleReceivableLeg()
    {
        var fixture = ArrangeSale(ShopRole.Owner, dueAmount: 550m, hasCustomer: true);
        var saved = CaptureSavedReturn();

        var result = await CreateHandler().HandleAsync(
            Command(fixture.User.Id, fixture.Shop.Id, fixture.Sale.Id, fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.CreditNote),
            CancellationToken.None);

        Assert.False(result.IsError);
        var settlement = Assert.Single(saved().Settlements);
        Assert.Equal(ReturnSettlementKind.ReceivableReduction, settlement.Kind);
        Assert.Equal(220m, settlement.Amount);
        await _creditNoteRepository.DidNotReceive().AddAsync(Arg.Any<CreditNote>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecordReturn_WalkInDueReduction_PostsReceivableWithoutCustomer()
    {
        var fixture = ArrangeSale(ShopRole.Owner, dueAmount: 50m);
        var saved = CaptureSavedReturn();

        var result = await CreateHandler().HandleAsync(
            Command(fixture.User.Id, fixture.Shop.Id, fixture.Sale.Id, fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Collection(
            saved().Settlements,
            receivable =>
            {
                Assert.Equal(ReturnSettlementKind.ReceivableReduction, receivable.Kind);
                Assert.Equal(50m, receivable.Amount);
                Assert.Null(receivable.CustomerId);
                Assert.Null(receivable.CustomerLedgerEntryId);
            },
            refund =>
            {
                Assert.Equal(ReturnSettlementKind.ExternalRefund, refund.Kind);
                Assert.Equal(170m, refund.Amount);
            });
    }

    [Fact]
    public async Task RecordReturn_ZeroRefund_PostsSnapshotWithoutSettlement()
    {
        var fixture = ArrangeSale(ShopRole.Owner);
        var saved = CaptureSavedReturn();

        var result = await CreateHandler().HandleAsync(
            Command(fixture.User.Id, fixture.Shop.Id, fixture.Sale.Id, fixture.SaleItem.Id,
                payoutDestination: null, approvedRefundAmount: 0m, lineNotes: "Outside policy"),
            CancellationToken.None);

        Assert.False(result.IsError);
        var saleReturn = saved();
        Assert.Equal(ReturnAccountingStatus.Balanced, saleReturn.AccountingStatus);
        Assert.Empty(saleReturn.Settlements);
        Assert.Equal(0m, saleReturn.AdjustmentTaxableAmount);
        Assert.Equal(220m, saleReturn.OriginalReturnedGross);
        Assert.Equal(12m, fixture.Batch.Quantity);
    }

    [Fact]
    public async Task RecordReturn_UnsupportedPolicy_RefusedWithoutSaving()
    {
        var fixture = ArrangeSale(ShopRole.Owner);
        var refusing = Substitute.For<IReturnAccountingPolicy>();
        refusing.Classify(Arg.Any<IReadOnlyList<ReturnAccountingLineRequest>>())
            .Returns(Errors.Sale.ReturnAccountingPolicyUnsupported(fixture.SaleItem.Id));
        _accountingPolicy = refusing;

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund),
            CancellationToken.None);

        Assert.Equal("SaleReturn.AccountingPolicyUnsupported", result.FirstError.Code);
        Assert.Equal(10m, fixture.Batch.Quantity);
        await _saleReturnRepository.DidNotReceive().AddAsync(Arg.Any<SaleReturn>(), Arg.Any<CancellationToken>());
        await _stockTransactionRepository.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).RollbackTransactionAsync(Arg.Any<CancellationToken>());
    }

    private Func<SaleReturn> CaptureSavedReturn()
    {
        SaleReturn? saved = null;
        _saleReturnRepository.AddAsync(Arg.Any<SaleReturn>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask)
            .AndDoes(x => saved = x.ArgAt<SaleReturn>(0));
        return () => saved ?? throw new InvalidOperationException("No return was saved.");
    }

    private SaleReturnFixture ArrangeSale(
        ShopRole role,
        decimal dueAmount = 0m,
        bool hasCustomer = false,
        decimal itemDiscountAmount = 0m,
        decimal saleDiscountAmount = 0m)
    {
        var user = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Shop", "Address", "City", "State", "560001", null, null, null);
        var customerId = hasCustomer ? Guid.NewGuid() : (Guid?)null;
        var itemId = Guid.NewGuid();
        var batch = InventoryBatch.Create(
            shop.Id,
            itemId,
            "B-001",
            quantity: 10m,
            costPrice: 80m,
            mrp: 120m,
            salesPrice: 100m,
            taxRatePercent: 10m,
            taxIncluded: false,
            expiryDate: null,
            manufacturingDate: null,
            supplierId: null,
            user.Id).Value;
        var inventory = Intelibill.Domain.Entities.Inventory.Create(
            shop.Id,
            itemId,
            quantity: 20m,
            reorderLevel: 0m,
            maxLevel: 100m,
            createdBy: user.Id).Value;
        var saleItem = SaleItem.CreateGoods(
            shop.Id,
            itemId,
            batch.Id,
            lineName: "Item",
            lineCode: "BC-001",
            quantity: 5m,
            costPrice: 80m,
            salesPrice: 100m,
            mrp: 120m,
            taxRatePercent: 10m,
            isPriceIncludingTax: false,
            hasPriceMismatch: false,
            itemDiscountAmount: itemDiscountAmount,
            saleDiscountAmount: saleDiscountAmount);

        var sale = CreateReturnableSale(dueAmount, hasCustomer, shop, customerId, saleItem);

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>())
            .Returns(ShopMembership.Create(shop.Id, user.Id, role, true));
        _shopRepository.GetActiveRoleAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(role);
        _saleRepository.GetByIdAsync(sale.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(sale);
        _saleReturnRepository.GetBySaleAsync(shop.Id, sale.Id, Arg.Any<CancellationToken>()).Returns([]);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _inventoryRepository.GetByItemAsync(shop.Id, itemId, Arg.Any<CancellationToken>()).Returns(inventory);
        if (sale.CustomerId.HasValue)
        {
            _customerLedgerEntryRepository.GetCustomerBalanceAsync(shop.Id, sale.CustomerId.Value, Arg.Any<CancellationToken>())
                .Returns(dueAmount);
        }

        return new SaleReturnFixture(user, shop, sale, saleItem, batch, inventory);
    }

    private static Sale CreateReturnableSale(
        decimal dueAmount,
        bool hasCustomer,
        Shop shop,
        Guid? customerId,
        SaleItem saleItem)
    {
        var totalAmount = saleItem.TotalAmount;
        var totalTaxAmount = saleItem.TaxAmount;

        var sale = TestSales.Create(
            shop.Id,
            "INV-001",
            customerId,
            customerName: hasCustomer ? "Customer" : null,
            customerPhone: null,
            paymentMethod: PaymentMethod.Cash,
            DateTimeOffset.UtcNow,
            paidAmount: totalAmount - dueAmount,
            dueAmount,
            totalAmount: totalAmount,
            totalTaxAmount: totalTaxAmount,
            [saleItem]);
        return sale;
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static RecordSaleReturnCommand Command(
        Guid userId,
        Guid shopId,
        Guid saleId,
        Guid saleItemId,
        ReturnPayoutDestination? payoutDestination,
        SaleReturnCondition condition = SaleReturnCondition.Restockable,
        decimal? approvedRefundAmount = null,
        string? lineNotes = "Sealed",
        decimal? dueReductionOverrideAmount = null,
        string? dueOverrideReason = null,
        DateTimeOffset? creditNoteExpiresAt = null,
        string? creditNoteReason = null) =>
#pragma warning restore IB1004
        new(
            userId,
            shopId,
            saleId,
            payoutDestination,
            dueReductionOverrideAmount,
            dueOverrideReason,
            Notes: "Customer returned sealed items",
            CreditNoteExpiresAt: creditNoteExpiresAt,
            CreditNoteReason: creditNoteReason,
            Items: [new RecordSaleReturnItemCommand(saleItemId, 2m, SaleLineType.Goods, condition, approvedRefundAmount, lineNotes)]);

    private static SaleReturn MakeSaleReturn(Guid shopId, Guid saleId, Guid saleItemId, decimal quantity)
    {
        var returnItem = SaleReturnItem.Create(
            shopId,
            saleId,
            saleItemId,
            quantity,
            SaleReturnCondition.Restockable,
            originalCostPrice: 80m,
            originalSalesPrice: 100m,
            originalTaxRatePercent: 10m,
            originalIsPriceIncludingTax: false,
            maxRefundAmount: quantity * 110m,
            approvedRefundAmount: quantity * 110m,
            taxableAmount: quantity * 100m,
            taxAmount: quantity * 10m,
            notes: null).Value;

        var returnLine = new SaleReturnLineInput(
            returnItem.ShopId,
            returnItem.SaleItemId,
            returnItem.Quantity,
            returnItem.Condition,
            returnItem.OriginalCostPrice,
            returnItem.OriginalSalesPrice,
            returnItem.OriginalTaxRatePercent,
            returnItem.OriginalIsPriceIncludingTax,
            returnItem.MaxRefundAmount,
            returnItem.ApprovedRefundAmount,
            returnItem.TaxableAmount,
            returnItem.TaxAmount,
            returnItem.Notes);

        return SaleReturn.Record(
            shopId,
            saleId,
            $"RET-{Guid.NewGuid():N}",
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow),
            Guid.NewGuid(),
            notes: null,
            totalRefundAmount: quantity * 110m,
            dueReductionAmount: 0m,
            payoutAmount: quantity * 110m,
            payoutDestination: ReturnPayoutDestination.Refund,
            totalTaxableAmount: quantity * 100m,
            totalTaxAmount: quantity * 10m,
            customerBalanceBefore: null,
            customerBalanceAfter: null,
            [returnLine]).Value;
    }

    private sealed record SaleReturnFixture(
        User User,
        Shop Shop,
        Sale Sale,
        SaleItem SaleItem,
        InventoryBatch Batch,
        Intelibill.Domain.Entities.Inventory Inventory);

    [Fact]
    public async Task ClosedPeriod_RefusesReturn_BeforeTheSaleLock()
    {
        _time.Now = DateTimeOffset.Parse("2026-10-20T20:30:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var fixture = ArrangeSale(ShopRole.Owner, dueAmount: 300m, hasCustomer: true);
        _postingPeriods.AuthorizeForWriteAsync(fixture.Shop.Id, new DateOnly(2026, 10, 21), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr.ErrorOr<PostingPeriodLease>>(Errors.PostingPeriod.Closed(new DateOnly(2026, 10, 1))));

        var result = await CreateHandler().HandleAsync(
            Command(
                fixture.User.Id,
                fixture.Shop.Id,
                fixture.Sale.Id,
                fixture.SaleItem.Id,
                payoutDestination: ReturnPayoutDestination.Refund),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("PostingPeriod.Closed", result.FirstError.Code);
        await _saleRepository.DidNotReceive().LockForReturnMutationAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _saleReturnRepository.DidNotReceive().AddAsync(Arg.Any<SaleReturn>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().CommitTransactionAsync(Arg.Any<CancellationToken>());
        await _unitOfWork.Received().RollbackTransactionAsync(Arg.Any<CancellationToken>());
    }
    [Fact]
    public async Task KeyedReturn_SuspendedOwner_IsRefusedBeforeReplay()
    {
        var fixture = ArrangeSale(ShopRole.Owner, 0m, false);
        var member = ShopMembership.Create(fixture.Shop.Id, fixture.User.Id, ShopRole.Owner, true);
        member.ChangeAuthority(ShopRole.Owner, MembershipStatus.Suspended);
        _shopRepository.GetMembershipAsync(fixture.User.Id, fixture.Shop.Id, Arg.Any<CancellationToken>()).Returns(member);
        _saleRepository.ExistsAsync(fixture.Shop.Id, fixture.Sale.Id, Arg.Any<CancellationToken>()).Returns(true);
        var command = Command(
            fixture.User.Id,
            fixture.Shop.Id,
            fixture.Sale.Id,
            fixture.SaleItem.Id,
            ReturnPayoutDestination.Refund) with
        { OperationKey = "committed-key" };
        var result = await CreateHandler().HandleAsync(command, default);
        Assert.Equal("Shop.MembershipNotFound", result.FirstError.Code);
        Assert.Empty(_executor.ReceivedCalls());
    }
}
