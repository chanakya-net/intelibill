using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.CreditNotes;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Services.CreditNotes;

public sealed class CreditNoteDocumentBuilderTests
{
    private static readonly Guid ShopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ActorId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Line1SaleItemId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Line2SaleItemId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly DateOnly InvoiceDate = new(2026, 11, 4);
    private static readonly DateTimeOffset InvoiceAt = new(2026, 11, 4, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly ReturnDate = new(2026, 11, 10);
    private static readonly DateTimeOffset ReturnAt = new(2026, 11, 10, 10, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions GoldenJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = true,
    };

    private static readonly InvoiceSeller RegularKarnatakaSeller = new(
        "Main Shop Pvt Ltd",
        "Main Shop",
        "42 MG Road, Bengaluru",
        "29",
        "Karnataka",
        "29AAPFU0939F1ZR",
        TaxRegime.Regular);

    private static readonly InvoiceBuyer WalkInBuyer = new("Ravi", "9876543210", null, null, null, null);

    private static readonly InvoiceBuyer RegisteredTamilNaduBuyer = new(
        "Buyer Pvt Ltd",
        "9123456780",
        "4 Market St, Chennai",
        "33AABCT1332L1ZL",
        "33",
        "Tamil Nadu");

    [Fact]
    public void Build_IntrastateFullReturn_MatchesGolden()
    {
        var (sale, saleReturn) = CreateSingleLineFixture(
            invoiceNumber: "A/2627/000001",
            seller: RegularKarnatakaSeller,
            buyer: WalkInBuyer,
            posCode: "29",
            posName: "Karnataka",
            isInterstate: false,
            approvedRefund: 118m,
            taxable: 100m,
            tax: 18m);

        var built = CreditNoteDocumentBuilder.Build(Context("CN/2627/000001"), sale, saleReturn);

        Assert.False(built.IsError);
        AssertMatchesGolden("intrastate-full-return.json", built.Value!);
    }

    [Fact]
    public void Build_InterstateB2bReturn_MatchesGolden()
    {
        var (sale, saleReturn) = CreateSingleLineFixture(
            invoiceNumber: "A/2627/000002",
            seller: RegularKarnatakaSeller,
            buyer: RegisteredTamilNaduBuyer,
            posCode: "33",
            posName: "Tamil Nadu",
            isInterstate: true,
            approvedRefund: 118m,
            taxable: 100m,
            tax: 18m);

        var built = CreditNoteDocumentBuilder.Build(Context("CN/2627/000002"), sale, saleReturn);

        Assert.False(built.IsError);
        AssertMatchesGolden("interstate-b2b-return.json", built.Value!);
    }

    [Fact]
    public void Build_PartialOddPaisaReturn_AssignsOddPaisaToCgstAndMatchesGolden()
    {
        var (sale, saleReturn) = CreateSingleLineFixture(
            invoiceNumber: "A/2627/000001",
            seller: RegularKarnatakaSeller,
            buyer: WalkInBuyer,
            posCode: "29",
            posName: "Karnataka",
            isInterstate: false,
            approvedRefund: 50m,
            taxable: 42.37m,
            tax: 7.63m);

        var built = CreditNoteDocumentBuilder.Build(Context("CN/2627/000003"), sale, saleReturn);

        Assert.False(built.IsError);
        AssertMatchesGolden("partial-odd-paisa-return.json", built.Value!);
    }

    [Fact]
    public void Build_MixedTaxableAndExemptInvoiceCumBill_MatchesGolden()
    {
        var item1 = WithId(
            SaleItem.CreateGoods(
                ShopId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                "Steel Bottle",
                "BOTTLE",
                1m,
                60m,
                100m,
                120m,
                18m,
                false,
                false,
                hsnCode: "7323"),
            Line1SaleItemId);
        var item2 = WithId(
            SaleItem.CreateGoods(
                ShopId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                "Fresh Milk",
                "MILK",
                1m,
                30m,
                50m,
                55m,
                0m,
                false,
                false,
                hsnCode: "0401"),
            Line2SaleItemId);
        var sale = TestSales.Create(
            ShopId, "A/2627/000004", null, "Ravi", "9876543210", PaymentMethod.Cash, InvoiceAt, 168m, 0m, 168m, 18m, [item1, item2]);

        var components = new List<InvoiceTaxComponent>
        {
            new(TaxComponentKind.Cgst, 9m, 100m, 9m),
            new(TaxComponentKind.Sgst, 9m, 100m, 9m),
        };
        var inv = new IssuedInvoiceSnapshot(
            IssuedInvoiceSnapshot.CurrentVersion,
            InvoiceDocumentType.InvoiceCumBillOfSupply,
            InvoiceAt,
            InvoiceDate,
            2026,
            "A",
            "A/2627/000004",
            RegularKarnatakaSeller,
            WalkInBuyer,
            "29",
            "Karnataka",
            false,
            false,
            [
                new InvoiceDocumentLine(
                    1,
                    "Steel Bottle",
                    "7323",
                    "NOS",
                    1m,
                    100m,
                    0m,
                    100m,
                    18m,
                    false,
                    components,
                    118m,
                    GstSupplyClass.Taxable,
                    Line1SaleItemId),
                new InvoiceDocumentLine(
                    2,
                    "Fresh Milk",
                    "0401",
                    "LTR",
                    1m,
                    50m,
                    0m,
                    50m,
                    0m,
                    true,
                    [],
                    50m,
                    GstSupplyClass.Exempt,
                    Line2SaleItemId),
            ],
            new InvoiceDocumentTotals(100m, 50m, components, 18m, 0m, 168m),
            [],
            default(InvoiceSignatureMode),
            InvoiceDocumentBuilder.TaxCalculation);
        sale.AttachInvoiceDocument(inv, GstReturnMonth.Of(InvoiceDate));

        var saleReturn = SaleReturn.Record(
            ShopId, sale.Id, "RET-20261110-0004", ReturnAt, new BusinessDay(ReturnDate, BusinessTimeZones.DefaultId), ActorId,
            null, 168m, 0m, 168m, ReturnPayoutDestination.Refund, 150m, 18m, null, null,
            [
                new SaleReturnLineInput(
                    ShopId,
                    Line1SaleItemId,
                    1m,
                    SaleReturnCondition.Restockable,
                    60m,
                    100m,
                    18m,
                    false,
                    118m,
                    118m,
                    100m,
                    18m,
                    null),
                new SaleReturnLineInput(
                    ShopId,
                    Line2SaleItemId,
                    1m,
                    SaleReturnCondition.Restockable,
                    30m,
                    50m,
                    0m,
                    false,
                    50m,
                    50m,
                    50m,
                    0m,
                    null),
            ]).Value;
        var accounting = ReturnAccountingSnapshot.Create(
            "proportional-line-tax/1",
            [
                new ReturnLineAccounting(Line1SaleItemId, 100m, 18m, 0m),
                new ReturnLineAccounting(Line2SaleItemId, 50m, 0m, 0m),
            ],
            [new ReturnSettlementInput(ReturnSettlementKind.ExternalRefund, 168m)]).Value;
        Assert.False(saleReturn.PostAccounting(accounting).IsError);

        var built = CreditNoteDocumentBuilder.Build(Context("CN/2627/000004"), sale, saleReturn);

        Assert.False(built.IsError);
        AssertMatchesGolden("mixed-taxable-exempt-return.json", built.Value!);
    }

    [Fact]
    public void Build_ChandigarhIntrastate_UsesUtgstInsteadOfSgst()
    {
        var utSeller = RegularKarnatakaSeller with { StateCode = "04", StateName = "Chandigarh", Gstin = "04AAPFU0939F1Z3" };
        var (sale, saleReturn) = CreateSingleLineFixture(
            invoiceNumber: "A/2627/000005",
            seller: utSeller,
            buyer: WalkInBuyer,
            posCode: "04",
            posName: "Chandigarh",
            isInterstate: false,
            approvedRefund: 118m,
            taxable: 100m,
            tax: 18m);

        var built = CreditNoteDocumentBuilder.Build(Context("CN/2627/000005"), sale, saleReturn);

        Assert.False(built.IsError);
        var line = Assert.Single(built.Value!.Lines);
        Assert.Equal([TaxComponentKind.Cgst, TaxComponentKind.Utgst], line.TaxComponents.Select(c => c.Kind).ToArray());
        Assert.Equal(9m, line.TaxComponents[0].Amount);
        Assert.Equal(9m, line.TaxComponents[1].Amount);
    }

    [Fact]
    public void Build_RefundAbovePaidShare_OmitsCommercialNonTaxRemainder()
    {
        var (sale, saleReturn) = CreateSingleLineFixture(
            invoiceNumber: "A/2627/000006",
            seller: RegularKarnatakaSeller,
            buyer: WalkInBuyer,
            posCode: "29",
            posName: "Karnataka",
            isInterstate: false,
            approvedRefund: 150m,
            taxable: 100m,
            tax: 18m,
            nonTax: 32m);

        var built = CreditNoteDocumentBuilder.Build(Context("CN/2627/000006"), sale, saleReturn);

        Assert.False(built.IsError);
        Assert.Equal(118m, built.Value!.Totals.NoteValue);
        Assert.Equal(100m, built.Value.Totals.TaxableValue);
        Assert.Equal(18m, built.Value.Totals.TotalTax);
    }

    [Fact]
    public void Build_ZeroRefundLineOmitted_AndAllZeroReturnsNull()
    {
        var (sale, saleReturn) = CreateSingleLineFixture(
            invoiceNumber: "A/2627/000007",
            seller: RegularKarnatakaSeller,
            buyer: WalkInBuyer,
            posCode: "29",
            posName: "Karnataka",
            isInterstate: false,
            approvedRefund: 20m,
            taxable: 0m,
            tax: 0m,
            nonTax: 20m);

        var built = CreditNoteDocumentBuilder.Build(Context("CN/2627/000007"), sale, saleReturn);

        Assert.False(built.IsError);
        Assert.Null(built.Value);
    }

    [Fact]
    public void Build_SnapshotlessOrCompositionSeller_ReturnsNull()
    {
        var (compositionSale, compositionReturn) = CreateSingleLineFixture(
            invoiceNumber: "A/2627/000008",
            seller: RegularKarnatakaSeller with { TaxRegime = TaxRegime.Composition },
            buyer: WalkInBuyer,
            posCode: "29",
            posName: "Karnataka",
            isInterstate: false,
            approvedRefund: 100m,
            taxable: 100m,
            tax: 0m);

        Assert.Null(CreditNoteDocumentBuilder.Build(Context("CN/2627/000008"), compositionSale, compositionReturn).Value);

        var item = WithId(
            SaleItem.CreateGoods(ShopId, Guid.NewGuid(), Guid.NewGuid(), "Steel Bottle", "BOTTLE", 1m, 60m, 100m, 120m, 18m, false, false),
            Line1SaleItemId);
        var noDocSale = TestSales.Create(
            ShopId, "LEGACY-1", null, "Ravi", "9876543210", PaymentMethod.Cash, InvoiceAt, 118m, 0m, 118m, 18m, [item]);

        Assert.Null(CreditNoteDocumentBuilder.Build(Context("CN/2627/000009"), noDocSale, compositionReturn).Value);
    }

    [Fact]
    public void Build_V2InvoiceSnapshotWithoutSaleItemId_ResolvesPositionallyAndCopiesOriginalHsnAndUqc()
    {
        var (sale, saleReturn) = CreateSingleLineFixture(
            invoiceNumber: "A/2627/000010",
            seller: RegularKarnatakaSeller,
            buyer: WalkInBuyer,
            posCode: "29",
            posName: "Karnataka",
            isInterstate: false,
            approvedRefund: 118m,
            taxable: 100m,
            tax: 18m,
            snapshotVersion: 2,
            includeSaleItemIdOnInvoiceLine: false,
            invoiceHsn: "847130",
            invoiceUom: "PCS");

        var built = CreditNoteDocumentBuilder.Build(Context("CN/2627/000010"), sale, saleReturn);

        Assert.False(built.IsError);
        var line = Assert.Single(built.Value!.Lines);
        Assert.Equal("847130", line.HsnOrSac);
        Assert.Equal("PCS", line.Uom);
        Assert.Equal(Line1SaleItemId, line.SaleItemId);
    }

    private static CreditNoteIssueContext Context(string number) =>
        new("CN", number, ReturnAt, ReturnDate, FiscalYear.ForDate(ReturnAt));

    private static (Sale Sale, SaleReturn SaleReturn) CreateSingleLineFixture(
        string invoiceNumber,
        InvoiceSeller seller,
        InvoiceBuyer buyer,
        string posCode,
        string posName,
        bool isInterstate,
        decimal approvedRefund,
        decimal taxable,
        decimal tax,
        decimal nonTax = 0m,
        int snapshotVersion = IssuedInvoiceSnapshot.CurrentVersion,
        bool includeSaleItemIdOnInvoiceLine = true,
        string invoiceHsn = "7323",
        string invoiceUom = "NOS")
    {
        var rate = seller.TaxRegime == TaxRegime.Regular ? 18m : 0m;
        var item = WithId(
            SaleItem.CreateGoods(
                ShopId, Guid.NewGuid(), Guid.NewGuid(), "Steel Bottle", "BOTTLE",
                1m, 60m, 100m, 120m, rate, false, false, hsnCode: "9999"),
            Line1SaleItemId);
        var saleTotal = seller.TaxRegime == TaxRegime.Regular ? 118m : 100m;
        var saleTax = seller.TaxRegime == TaxRegime.Regular ? 18m : 0m;
        var sale = TestSales.Create(
            ShopId, invoiceNumber, null, buyer.Name, buyer.Phone, PaymentMethod.Cash, InvoiceAt,
            saleTotal, 0m, saleTotal, saleTax, [item]);

        var invComponents = seller.TaxRegime != TaxRegime.Regular
            ? new List<InvoiceTaxComponent>()
            : isInterstate
                ? [new InvoiceTaxComponent(TaxComponentKind.Igst, 18m, 100m, 18m)]
                : [
                    new InvoiceTaxComponent(TaxComponentKind.Cgst, 9m, 100m, 9m),
                    new InvoiceTaxComponent(posCode == "04" ? TaxComponentKind.Utgst : TaxComponentKind.Sgst, 9m, 100m, 9m),
                ];
        var docType = seller.TaxRegime == TaxRegime.Regular
            ? InvoiceDocumentType.TaxInvoice
            : InvoiceDocumentType.BillOfSupply;
        var inv = new IssuedInvoiceSnapshot(
            snapshotVersion,
            docType,
            InvoiceAt,
            InvoiceDate,
            2026,
            "A",
            invoiceNumber,
            seller,
            buyer,
            posCode,
            posName,
            isInterstate,
            false,
            [
                new InvoiceDocumentLine(
                    1,
                    "Steel Bottle",
                    invoiceHsn,
                    invoiceUom,
                    1m,
                    100m,
                    0m,
                    100m,
                    rate,
                    seller.TaxRegime != TaxRegime.Regular,
                    invComponents,
                    saleTotal,
                    seller.TaxRegime == TaxRegime.Regular ? GstSupplyClass.Taxable : GstSupplyClass.Exempt,
                    includeSaleItemIdOnInvoiceLine ? Line1SaleItemId : null),
            ],
            new InvoiceDocumentTotals(
                seller.TaxRegime == TaxRegime.Regular ? 100m : 0m,
                seller.TaxRegime == TaxRegime.Regular ? 0m : 100m,
                invComponents,
                saleTax,
                0m,
                saleTotal),
            [],
            default(InvoiceSignatureMode),
            InvoiceDocumentBuilder.TaxCalculation);
        sale.AttachInvoiceDocument(inv, GstReturnMonth.Of(InvoiceDate));

        var maxRefund = Math.Max(saleTotal, approvedRefund);
        var lineTaxable = taxable + nonTax;
        var saleReturnOrError = SaleReturn.Record(
            ShopId, sale.Id, "RET-20261110-0001", ReturnAt, new BusinessDay(ReturnDate, BusinessTimeZones.DefaultId), ActorId,
            null, approvedRefund, 0m, approvedRefund, ReturnPayoutDestination.Refund, lineTaxable, tax, null, null,
            [new SaleReturnLineInput(
                ShopId,
                Line1SaleItemId,
                1m,
                SaleReturnCondition.Restockable,
                60m,
                100m,
                rate,
                false,
                maxRefund,
                approvedRefund,
                lineTaxable,
                tax,
                "Partial or adjusted refund")]);
        Assert.False(saleReturnOrError.IsError, saleReturnOrError.IsError ? saleReturnOrError.FirstError.Code : null);
        var saleReturn = saleReturnOrError.Value;
        var accounting = ReturnAccountingSnapshot.Create(
            "proportional-line-tax/1",
            [new ReturnLineAccounting(Line1SaleItemId, taxable, tax, nonTax)],
            [new ReturnSettlementInput(ReturnSettlementKind.ExternalRefund, approvedRefund)]).Value;
        Assert.False(saleReturn.PostAccounting(accounting).IsError);

        return (sale, saleReturn);
    }

    private static SaleItem WithId(SaleItem item, Guid id)
    {
        typeof(BaseEntity).GetProperty(nameof(BaseEntity.Id))!.SetValue(item, id);
        return item;
    }

    private static void AssertMatchesGolden(string fileName, IssuedCreditNoteSnapshot actual)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Features", "Sales", "Services", "CreditNotes", "Golden", fileName);
        var expectedJson = File.ReadAllText(path);
        var actualJson = JsonSerializer.Serialize(actual, GoldenJsonOptions);

        Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(expectedJson), JsonNode.Parse(actualJson)),
            $"Snapshot did not match golden {fileName}.\nActual:\n{actualJson}");
    }
}
