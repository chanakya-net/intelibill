using ErrorOr;
using Intelibill.Application.Features.Sales.Queries.GetSaleReturnCreditNote;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using NSubstitute;
using Errors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Queries.GetSaleReturnCreditNote;

public sealed class GetSaleReturnCreditNoteQueryHandlerTests
{
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IShopRepository _shops = Substitute.For<IShopRepository>();
    private readonly ISaleReturnRepository _saleReturns = Substitute.For<ISaleReturnRepository>();

    private GetSaleReturnCreditNoteQueryHandler CreateHandler() =>
        new(_users, _shops, _saleReturns);

    [Fact]
    public async Task Handle_WhenCreditNoteIssued_ReturnsDocumentDto()
    {
        var (user, shop, saleReturn, snapshot) = ArrangeWithCreditNote(voided: false);

        var result = await CreateHandler().Handle(
            new GetSaleReturnCreditNoteQuery(shop.Id, user.Id, saleReturn.Id),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(saleReturn.Id, result.Value.SaleReturnId);
        Assert.Equal(saleReturn.ReturnNumber, result.Value.ReturnNumber);
        Assert.Equal(GstCreditNoteStatus.Issued, result.Value.Status);
        Assert.Null(result.Value.VoidedAt);
        Assert.Null(result.Value.VoidReason);
        Assert.Equal(snapshot, result.Value.Document);
    }

    [Fact]
    public async Task Handle_WhenCreditNoteCancelled_ReturnsCancelledStatusAndVoidAudit()
    {
        var (user, shop, saleReturn, _) = ArrangeWithCreditNote(voided: true);

        var result = await CreateHandler().Handle(
            new GetSaleReturnCreditNoteQuery(shop.Id, user.Id, saleReturn.Id),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(GstCreditNoteStatus.Cancelled, result.Value.Status);
        Assert.NotNull(result.Value.VoidedAt);
        Assert.Equal("Entered twice", result.Value.VoidReason);
    }

    [Fact]
    public async Task Handle_WhenReturnHasNoCreditNote_ReturnsGstCreditNoteNotFound()
    {
        var (user, shop, saleReturn) = ArrangeWithoutCreditNote();

        var result = await CreateHandler().Handle(
            new GetSaleReturnCreditNoteQuery(shop.Id, user.Id, saleReturn.Id),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.GstCreditNote.NotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task Handle_WhenReturnMissing_ReturnsSaleReturnNotFound()
    {
        var user = User.CreateWithEmail("owner@example.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main Shop", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        _users.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shops.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shops.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>())
            .Returns(ShopMembership.Create(shop.Id, user.Id, ShopRole.Owner, true));

        var missingId = Guid.NewGuid();
        var result = await CreateHandler().Handle(
            new GetSaleReturnCreditNoteQuery(shop.Id, user.Id, missingId),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.ReturnNotFound(missingId).Code, result.FirstError.Code);
    }

    private (User User, Shop Shop, SaleReturn SaleReturn) ArrangeWithoutCreditNote()
    {
        var user = User.CreateWithEmail("owner@example.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main Shop", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        var saleItemId = Guid.NewGuid();
        var date = new DateOnly(2026, 11, 10);
        var at = new DateTimeOffset(2026, 11, 10, 10, 0, 0, TimeSpan.Zero);
        var line = new SaleReturnLineInput(
            shop.Id, saleItemId, 1m, SaleReturnCondition.Restockable, 80m, 100m, 18m, false, 118m, 118m, 100m, 18m, null);
        var saleReturn = SaleReturn.Record(
            shop.Id,
            Guid.NewGuid(),
            "RET-20261110-0001",
            at,
            new BusinessDay(date, BusinessTimeZones.DefaultId),
            user.Id,
            null,
            118m,
            0m,
            118m,
            ReturnPayoutDestination.Refund,
            100m,
            18m,
            null,
            null,
            [line]).Value;
        var accounting = ReturnAccountingSnapshot.Create(
            "proportional-line-tax/1",
            [new ReturnLineAccounting(saleItemId, 100m, 18m, 0m)],
            [new ReturnSettlementInput(ReturnSettlementKind.ExternalRefund, 118m)]).Value;
        Assert.False(saleReturn.PostAccounting(accounting).IsError);

        _users.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shops.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shops.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>())
            .Returns(ShopMembership.Create(shop.Id, user.Id, ShopRole.Owner, true));
        _saleReturns.GetCreditNoteAsync(shop.Id, saleReturn.Id, Arg.Any<CancellationToken>()).Returns(saleReturn);

        return (user, shop, saleReturn);
    }

    private (User User, Shop Shop, SaleReturn SaleReturn, IssuedCreditNoteSnapshot Snapshot) ArrangeWithCreditNote(bool voided)
    {
        var (user, shop, saleReturn) = ArrangeWithoutCreditNote();
        var saleItemId = saleReturn.Items[0].SaleItemId;
        var seller = new InvoiceSeller(
            "Main Shop Pvt Ltd",
            "Main Shop",
            "42 MG Road",
            "29",
            "Karnataka",
            "29AAPFU0939F1ZR",
            TaxRegime.Regular);
        var buyer = new InvoiceBuyer("Ravi", "9876543210", null, null, null, null);
        var components = new List<InvoiceTaxComponent>
        {
            new(TaxComponentKind.Cgst, 9m, 100m, 9m),
            new(TaxComponentKind.Sgst, 9m, 100m, 9m),
        };
        var snapshot = new IssuedCreditNoteSnapshot(
            IssuedCreditNoteSnapshot.CurrentVersion,
            DocumentNature.CreditNote,
            saleReturn.ProcessedAt,
            saleReturn.BusinessDate,
            2026,
            "CN",
            "CN/2627/000001",
            seller,
            buyer,
            "29",
            "Karnataka",
            false,
            false,
            new OriginalInvoiceReference("A/2627/000001", new DateOnly(2026, 11, 4), InvoiceDocumentType.TaxInvoice, 2026, 118m),
            CreditNoteReason.SalesReturn,
            [new CreditNoteDocumentLine(
                1,
                1,
                saleItemId,
                "Steel Bottle",
                "7323",
                "NOS",
                1m,
                100m,
                18m,
                GstSupplyClass.Taxable,
                components,
                118m)],
            new CreditNoteTotals(100m, 0m, components, 18m, 118m),
            "per-line-tax-split/1");

        Assert.False(saleReturn.AttachCreditNote(snapshot, GstReturnMonth.Of(saleReturn.BusinessDate)).IsError);
        if (voided)
        {
            Assert.False(saleReturn.Void(
                saleReturn.ProcessedAt.AddDays(1),
                saleReturn.BusinessDate.AddDays(1),
                user.Id,
                "Entered twice").IsError);
        }

        return (user, shop, saleReturn, snapshot);
    }
}
