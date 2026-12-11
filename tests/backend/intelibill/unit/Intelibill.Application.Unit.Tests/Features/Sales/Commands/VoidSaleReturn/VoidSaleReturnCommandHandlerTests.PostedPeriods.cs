using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Unit.Tests.Common;
using Intelibill.Application.Features.Tills;
using Intelibill.Application.Features.Tills.Services;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Sales.Commands.VoidSaleReturn;
using Intelibill.Application.Features.Sales.Services.Returns;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Infrastructure.Services.Time;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Commands.VoidSaleReturn;

public sealed partial class VoidSaleReturnCommandHandlerTests
{
    private VoidSaleReturnFixture Arrange(
        ShopRole role,
        SaleReturnCondition condition = SaleReturnCondition.Restockable,
        decimal returnDueReductionAmount = 0m,
        decimal batchQuantity = 10m,
        decimal inventoryQuantity = 20m)
    {
        var user = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Shop", "Address", "City", "State", "560001", null, null, null);
        var customerId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var batch = InventoryBatch.Create(
            shop.Id,
            itemId,
            "B-001",
            batchQuantity,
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
            inventoryQuantity,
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
            hasPriceMismatch: false);
        var sale = TestSales.Create(
            shop.Id,
            "INV-001",
            customerId,
            "Customer",
            null,
            PaymentMethod.Credit,
            DateTimeOffset.UtcNow,
            paidAmount: 300m,
            dueAmount: 250m,
            totalAmount: 550m,
            totalTaxAmount: 50m,
            [saleItem]);
        var saleReturn = CreateVoidableReturn(condition, returnDueReductionAmount, user, shop, saleItem, sale);

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>())
            .Returns(ShopMembership.Create(shop.Id, user.Id, role, true));
        _shopRepository.GetActiveRoleAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(role);
        _saleReturnRepository.GetByIdWithItemsAsync(shop.Id, saleReturn.Id, Arg.Any<CancellationToken>())
            .Returns(saleReturn);
        _saleRepository.GetByIdAsync(sale.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(sale);
        _saleReturnRepository.GetVoidTargetAsync(shop.Id, saleReturn.Id, Arg.Any<CancellationToken>())
            .Returns(new SaleReturnVoidTarget(sale.Id, null));
        _saleRepository.LockForReturnMutationAsync(shop.Id, sale.Id, Arg.Any<CancellationToken>()).Returns(RowLockOutcome.Acquired);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _inventoryRepository.GetByItemAsync(shop.Id, itemId, Arg.Any<CancellationToken>()).Returns(inventory);
        _creditNoteRepository
            .GetBySaleReturnIdForUpdateWithRedemptionsAsync(shop.Id, saleReturn.Id, Arg.Any<CancellationToken>())
            .Returns((CreditNote?)null);

        return new VoidSaleReturnFixture(user, shop, sale, saleReturn, batch, inventory);
    }

    private static SaleReturn CreateVoidableReturn(
        SaleReturnCondition condition,
        decimal returnDueReductionAmount,
        User user,
        Shop shop,
        SaleItem saleItem,
        Sale sale)
    {
        var returnItem = SaleReturnItem.Create(
            shop.Id,
            sale.Id,
            saleItem.Id,
            quantity: 2m,
            condition,
            originalCostPrice: 80m,
            originalSalesPrice: 100m,
            originalTaxRatePercent: 10m,
            originalIsPriceIncludingTax: false,
            maxRefundAmount: 220m,
            approvedRefundAmount: 220m,
            taxableAmount: 200m,
            taxAmount: 20m,
            notes: condition == SaleReturnCondition.Wastage ? "Damaged" : "Sealed").Value;
        var saleReturnLine = new SaleReturnLineInput(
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

        var saleReturn = SaleReturn.Record(
            shop.Id,
            sale.Id,
            "RET-20260505-VOID01",
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow),
            user.Id,
            notes: null,
            totalRefundAmount: 220m,
            dueReductionAmount: returnDueReductionAmount,
            payoutAmount: 220m - returnDueReductionAmount,
            payoutDestination: ReturnPayoutDestination.Refund,
            totalTaxableAmount: 200m,
            totalTaxAmount: 20m,
            customerBalanceBefore: 250m,
            customerBalanceAfter: 250m - returnDueReductionAmount,
            [saleReturnLine]).Value;
        return saleReturn;
    }

    private sealed record VoidSaleReturnFixture(
        User User,
        Shop Shop,
        Sale Sale,
        SaleReturn SaleReturn,
        InventoryBatch Batch,
        Intelibill.Domain.Entities.Inventory Inventory);

    [Fact]
    public async Task ClosedPeriod_RefusesVoid_BeforeTheSaleLock()
    {
        _time.Now = DateTimeOffset.Parse("2026-10-20T20:30:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var fixture = Arrange(ShopRole.Owner, returnDueReductionAmount: 75m);
        _postingPeriods.AuthorizeForWriteAsync(fixture.Shop.Id, new DateOnly(2026, 10, 21), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr.ErrorOr<PostingPeriodLease>>(Errors.PostingPeriod.Closed(new DateOnly(2026, 10, 1))));

        var result = await CreateHandler().HandleAsync(
            new VoidSaleReturnCommand(fixture.User.Id, fixture.Shop.Id, fixture.SaleReturn.Id, "Duplicate return"),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("PostingPeriod.Closed", result.FirstError.Code);
        await _saleRepository.DidNotReceive().LockForReturnMutationAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        Assert.False(fixture.SaleReturn.IsVoided);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task ClosedOriginalCreditNoteMonth_RefusesVoidWithOriginalPeriodClosed_BeforeSaleLock()
#pragma warning restore CA1506
    {
        _time.Now = DateTimeOffset.Parse("2026-12-05T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var fixture = Arrange(ShopRole.Owner, returnDueReductionAmount: 75m);
        var noteMonthStart = new DateOnly(2026, 11, 1);
        _saleReturnRepository.GetVoidTargetAsync(fixture.Shop.Id, fixture.SaleReturn.Id, Arg.Any<CancellationToken>())
            .Returns(new SaleReturnVoidTarget(fixture.Sale.Id, noteMonthStart));
        _postingPeriods.AuthorizeForWriteAsync(
                fixture.Shop.Id,
                Arg.Is<IReadOnlyCollection<DateOnly>>(dates => dates.Contains(noteMonthStart)),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr.ErrorOr<IReadOnlyList<PostingPeriodLease>>>(Errors.PostingPeriod.Closed(noteMonthStart)));

        var result = await CreateHandler().HandleAsync(
            new VoidSaleReturnCommand(fixture.User.Id, fixture.Shop.Id, fixture.SaleReturn.Id, "Late void"),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("GstCreditNote.OriginalPeriodClosed", result.FirstError.Code);
        await _saleRepository.DidNotReceive().LockForReturnMutationAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        Assert.False(fixture.SaleReturn.IsVoided);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KeyedVoid_SuspendedOwner_IsRefusedBeforeReplay()
    {
        var fixture = Arrange(ShopRole.Owner);
        var member = ShopMembership.Create(fixture.Shop.Id, fixture.User.Id, ShopRole.Owner, true);
        member.ChangeAuthority(ShopRole.Owner, MembershipStatus.Suspended);
        _shopRepository.GetMembershipAsync(fixture.User.Id, fixture.Shop.Id, Arg.Any<CancellationToken>()).Returns(member);
        var result = await CreateHandler().HandleAsync(
            new(fixture.User.Id, fixture.Shop.Id, fixture.SaleReturn.Id, "Error", OperationKey: "committed-key"),
            default);
        Assert.Equal("Shop.MembershipNotFound", result.FirstError.Code);
        Assert.Empty(_executor.ReceivedCalls());
    }
}
