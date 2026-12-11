using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Unit.Tests.Policies;

public class GstOutwardProjectionTests
{
    private static readonly Guid ShopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SaleId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateOnly DocDate = new(2026, 11, 4);
    private static readonly DateTimeOffset IssuedAt = new(2026, 11, 4, 9, 0, 0, TimeSpan.Zero);
    private static readonly GstReturnMonth ReturnPeriod = GstReturnMonth.Of(DocDate);

    private static readonly InvoiceSeller RegularKarnatakaSeller = new(
        "Main Shop Pvt Ltd",
        "Main Shop",
        "42 MG Road, Bengaluru",
        "29",
        "Karnataka",
        "29AAPFU0939F1ZR",
        TaxRegime.Regular);

    private static readonly InvoiceSeller ChandigarhSeller = new(
        "Sector Shop LLP",
        "Sector Shop",
        "SCO 12, Sector 17, Chandigarh",
        "04",
        "Chandigarh",
        "04AAPFU0939F1Z3",
        TaxRegime.Regular);

    private static readonly InvoiceSeller CompositionSeller = new(
        "Main Shop Pvt Ltd",
        "Main Shop",
        "42 MG Road, Bengaluru",
        "29",
        "Karnataka",
        "29AAPFU0939F1ZR",
        TaxRegime.Composition);

    private static readonly InvoiceSeller UnregisteredSeller = new(
        "Corner Store",
        "Corner Store",
        "7 Temple St, Mysuru",
        "29",
        "Karnataka",
        null,
        TaxRegime.Unregistered);

    private static readonly InvoiceBuyer WalkInBuyer = new("Ravi", "9876543210", null, null, null, null);

    private static readonly InvoiceBuyer RegisteredTamilNaduBuyer = new(
        "Buyer Pvt Ltd",
        "9123456780",
        "4 Market St, Chennai",
        "33AABCT1332L1ZL",
        "33",
        "Tamil Nadu");

    [Fact]
    public void ForInvoice_Intrastate18Percent_ProjectsCgstAndSgst()
    {
        var line = CreateLine(
            1,
            "Steel Bottle",
            "7323",
            "NOS",
            1m,
            100.05m,
            18m,
            isExempt: false,
            [
                new InvoiceTaxComponent(TaxComponentKind.Cgst, 9m, 100.05m, 9.01m),
                new InvoiceTaxComponent(TaxComponentKind.Sgst, 9m, 100.05m, 9.00m),
            ],
            118.06m,
            GstSupplyClass.Taxable);
        var snapshot = CreateSnapshot(
            seller: RegularKarnatakaSeller,
            buyer: WalkInBuyer,
            lines: [line],
            totals: new InvoiceDocumentTotals(100.05m, 0m, line.TaxComponents, 18.01m, 0m, 118.06m));

        var rows = GstOutwardProjection.ForInvoice(ShopId, SaleId, snapshot, ReturnPeriod);

        var row = Assert.Single(rows);
        Assert.Equal(ShopId, row.ShopId);
        Assert.Equal(SaleId, row.SaleId);
        Assert.Null(row.SaleReturnId);
        Assert.Equal("29AAPFU0939F1ZR", row.Gstin);
        Assert.Equal(TaxRegime.Regular, row.SellerTaxRegime);
        Assert.Equal(GstDocumentKind.Invoice, row.DocKind);
        Assert.Equal(GstLedgerEntryKind.Original, row.EntryKind);
        Assert.Null(row.ReversesLineId);
        Assert.Equal(InvoiceDocumentType.TaxInvoice, row.DocType);
        Assert.Equal("A", row.DocSeries);
        Assert.Equal("A/2627/000001", row.DocNumber);
        Assert.Equal(DocDate, row.DocDate);
        Assert.Equal(202611, row.ReturnPeriod);
        Assert.Equal(GstBuyerRegistrationType.Unregistered, row.BuyerRegType);
        Assert.Equal("29", row.PlaceOfSupply);
        Assert.False(row.IsInterstate);
        Assert.False(row.IsUnionTerritoryTax);
        Assert.Equal(GstSupplyClass.Taxable, row.SupplyClass);
        Assert.False(row.NeedsClassReview);
        Assert.Equal(100.05m, row.TaxableValue);
        Assert.Equal(0m, row.Igst);
        Assert.Equal(9.01m, row.Cgst);
        Assert.Equal(9.00m, row.SgstUtgst);
        Assert.Equal(0m, row.Cess);
        Assert.Equal(118.06m, row.InvoiceValue);
        Assert.Equal(3, row.SnapshotVersion);
    }

    [Fact]
    public void ForInvoice_InterstateRegisteredBuyer_ProjectsIgstOnly()
    {
        var line = CreateLine(
            1,
            "Repair",
            "998719",
            "NA",
            1m,
            100m,
            18m,
            isExempt: false,
            [new InvoiceTaxComponent(TaxComponentKind.Igst, 18m, 100m, 18m)],
            118m,
            GstSupplyClass.Taxable);
        var snapshot = CreateSnapshot(
            seller: RegularKarnatakaSeller,
            buyer: RegisteredTamilNaduBuyer,
            placeOfSupplyCode: "33",
            placeOfSupplyName: "Tamil Nadu",
            isInterstate: true,
            lines: [line],
            totals: new InvoiceDocumentTotals(100m, 0m, line.TaxComponents, 18m, 0m, 118m));

        var row = Assert.Single(GstOutwardProjection.ForInvoice(ShopId, SaleId, snapshot, ReturnPeriod));

        Assert.True(row.IsInterstate);
        Assert.Equal("33", row.PlaceOfSupply);
        Assert.Equal("33AABCT1332L1ZL", row.BuyerGstin);
        Assert.Equal("33", row.BuyerStateCode);
        Assert.Equal(GstBuyerRegistrationType.Regular, row.BuyerRegType);
        Assert.Equal(18m, row.Igst);
        Assert.Equal(0m, row.Cgst);
        Assert.Equal(0m, row.SgstUtgst);
        Assert.False(row.IsUnionTerritoryTax);
    }

    [Fact]
    public void ForInvoice_UnionTerritorySeller_MarksUnionTerritoryTax()
    {
        var line = CreateLine(
            1,
            "Lamp",
            "9405",
            "NOS",
            2m,
            100m,
            18m,
            isExempt: false,
            [
                new InvoiceTaxComponent(TaxComponentKind.Cgst, 9m, 100m, 9m),
                new InvoiceTaxComponent(TaxComponentKind.Utgst, 9m, 100m, 9m),
            ],
            118m,
            GstSupplyClass.Taxable);
        var snapshot = CreateSnapshot(
            seller: ChandigarhSeller,
            buyer: WalkInBuyer,
            seriesCode: "C",
            placeOfSupplyCode: "04",
            placeOfSupplyName: "Chandigarh",
            lines: [line],
            totals: new InvoiceDocumentTotals(100m, 0m, line.TaxComponents, 18m, 0m, 118m));

        var row = Assert.Single(GstOutwardProjection.ForInvoice(ShopId, SaleId, snapshot, ReturnPeriod));

        Assert.True(row.IsUnionTerritoryTax);
        Assert.Equal(9m, row.Cgst);
        Assert.Equal(9m, row.SgstUtgst);
        Assert.Equal(0m, row.Igst);
    }

    [Fact]
    public void ForInvoice_MixedTaxableAndNilRated_ProjectsTwoRowsWithDistinctSupplyClasses()
    {
        var taxable = CreateLine(
            1,
            "Soap",
            "3401",
            "NOS",
            1m,
            100m,
            18m,
            isExempt: false,
            [
                new InvoiceTaxComponent(TaxComponentKind.Cgst, 9m, 100m, 9m),
                new InvoiceTaxComponent(TaxComponentKind.Sgst, 9m, 100m, 9m),
            ],
            118m,
            GstSupplyClass.Taxable);
        var nilRated = CreateLine(
            2,
            "Salt",
            "2501",
            "NOS",
            1m,
            40m,
            0m,
            isExempt: true,
            [],
            40m,
            GstSupplyClass.NilRated);
        var snapshot = CreateSnapshot(
            documentType: InvoiceDocumentType.InvoiceCumBillOfSupply,
            seller: RegularKarnatakaSeller,
            buyer: WalkInBuyer,
            lines: [taxable, nilRated],
            totals: new InvoiceDocumentTotals(100m, 40m, taxable.TaxComponents, 18m, 0m, 158m));

        var rows = GstOutwardProjection.ForInvoice(ShopId, SaleId, snapshot, ReturnPeriod);

        Assert.Equal(2, rows.Count);
        Assert.Equal(GstSupplyClass.Taxable, rows[0].SupplyClass);
        Assert.Equal(158m, rows[0].InvoiceValue);
        Assert.Equal(GstSupplyClass.NilRated, rows[1].SupplyClass);
        Assert.Equal(0m, rows[1].Igst + rows[1].Cgst + rows[1].SgstUtgst + rows[1].Cess);
        Assert.Equal(40m, rows[1].TaxableValue);
        Assert.Equal(158m, rows[1].InvoiceValue);
    }

    [Fact]
    public void ForInvoice_UnregisteredSeller_ReturnsNoRows()
    {
        var line = CreateLine(1, "Tea", null, "NOS", 1m, 80m, 0m, isExempt: false, [], 80m, GstSupplyClass.Taxable);
        var snapshot = CreateSnapshot(
            documentType: InvoiceDocumentType.Receipt,
            seller: UnregisteredSeller,
            buyer: WalkInBuyer,
            seriesCode: "",
            lines: [line],
            totals: new InvoiceDocumentTotals(80m, 0m, [], 0m, 0m, 80m));

        var rows = GstOutwardProjection.ForInvoice(ShopId, SaleId, snapshot, ReturnPeriod);

        Assert.Empty(rows);
    }

    [Fact]
    public void ForInvoice_CompositionSeller_ProjectsRowsWithCompositionRegimeAndZeroTax()
    {
        var line = CreateLine(1, "Notebook", "4820", "NOS", 4m, 80m, 0m, isExempt: false, [], 80m, GstSupplyClass.Taxable);
        var snapshot = CreateSnapshot(
            documentType: InvoiceDocumentType.BillOfSupply,
            seller: CompositionSeller,
            buyer: WalkInBuyer,
            seriesCode: "",
            lines: [line],
            totals: new InvoiceDocumentTotals(80m, 0m, [], 0m, 0m, 80m));

        var row = Assert.Single(GstOutwardProjection.ForInvoice(ShopId, SaleId, snapshot, ReturnPeriod));

        Assert.Equal(TaxRegime.Composition, row.SellerTaxRegime);
        Assert.Equal(InvoiceDocumentType.BillOfSupply, row.DocType);
        Assert.Equal(0m, row.Igst + row.Cgst + row.SgstUtgst + row.Cess);
        Assert.Equal(80m, row.TaxableValue);
    }

    [Fact]
    public void ForInvoice_V2SnapshotWithExemptLine_SetsExemptAndNeedsClassReview()
    {
        var line = CreateLine(1, "Fresh Milk", "0401", "NOS", 1m, 60m, 0m, isExempt: true, [], 60m, supplyClass: null);
        var snapshot = CreateSnapshot(
            version: 2,
            documentType: InvoiceDocumentType.BillOfSupply,
            seller: RegularKarnatakaSeller,
            buyer: WalkInBuyer,
            lines: [line],
            totals: new InvoiceDocumentTotals(0m, 60m, [], 0m, 0m, 60m));

        var row = Assert.Single(GstOutwardProjection.ForInvoice(ShopId, SaleId, snapshot, ReturnPeriod));

        Assert.Equal(GstSupplyClass.Exempt, row.SupplyClass);
        Assert.True(row.NeedsClassReview);
        Assert.Equal(2, row.SnapshotVersion);
    }

    [Fact]
    public void ForInvoice_CorruptedSnapshotTotalsMismatch_ThrowsInvalidOperationException()
    {
        var line = CreateLine(
            1,
            "Soap",
            "3401",
            "NOS",
            1m,
            100m,
            18m,
            isExempt: false,
            [
                new InvoiceTaxComponent(TaxComponentKind.Cgst, 9m, 100m, 9m),
                new InvoiceTaxComponent(TaxComponentKind.Sgst, 9m, 100m, 9m),
            ],
            118m,
            GstSupplyClass.Taxable);
        var badTaxable = CreateSnapshot(
            seller: RegularKarnatakaSeller,
            buyer: WalkInBuyer,
            lines: [line],
            totals: new InvoiceDocumentTotals(99m, 0m, line.TaxComponents, 18m, 0m, 118m));
        var badTax = CreateSnapshot(
            seller: RegularKarnatakaSeller,
            buyer: WalkInBuyer,
            lines: [line],
            totals: new InvoiceDocumentTotals(100m, 0m, line.TaxComponents, 17m, 0m, 118m));

        Assert.Throws<InvalidOperationException>(() =>
            GstOutwardProjection.ForInvoice(ShopId, SaleId, badTaxable, ReturnPeriod));
        Assert.Throws<InvalidOperationException>(() =>
            GstOutwardProjection.ForInvoice(ShopId, SaleId, badTax, ReturnPeriod));
    }

    [Fact]
    public void GstReturnMonth_FormatsPortalPeriodBoundariesAndOrdering()
    {
        var nov = GstReturnMonth.Of(new DateOnly(2026, 11, 14));
        var dec = GstReturnMonth.Of(new DateOnly(2026, 12, 1));
        var mar = GstReturnMonth.Of(new DateOnly(2027, 3, 31));
        var apr = GstReturnMonth.Of(new DateOnly(2026, 4, 1));

        Assert.Equal(202611, nov.Value);
        Assert.Equal("112026", nov.PortalPeriod);
        Assert.Equal(new DateOnly(2026, 11, 1), nov.FirstDay);
        Assert.Equal(new DateOnly(2026, 11, 30), nov.LastDay);
        Assert.True(nov < dec);
        Assert.True(dec > nov);
        Assert.True(nov <= new GstReturnMonth(202611));
        Assert.True(nov >= new GstReturnMonth(202611));
        Assert.Equal(12, apr.MonthsUntilInclusive(mar));
        Assert.True(GstReturnMonth.TryParse("2026-11", out var parsed));
        Assert.Equal(nov, parsed);
        Assert.False(GstReturnMonth.TryParse("2026-13", out _));
        Assert.False(GstReturnMonth.TryParse("202611", out _));
    }

    [Fact]
    public void SaleAttachInvoiceDocument_ProjectsRowsOnceAndRefusesSecondAttach()
    {
        var sale = TestSales.Create(
            ShopId,
            "A/2627/000001",
            null,
            "Ravi",
            "9876543210",
            PaymentMethod.Cash,
            IssuedAt,
            118m,
            0m,
            118m,
            18m,
            []);
        var line = CreateLine(
            1,
            "Soap",
            "3401",
            "NOS",
            1m,
            100m,
            18m,
            isExempt: false,
            [
                new InvoiceTaxComponent(TaxComponentKind.Cgst, 9m, 100m, 9m),
                new InvoiceTaxComponent(TaxComponentKind.Sgst, 9m, 100m, 9m),
            ],
            118m,
            GstSupplyClass.Taxable);
        var snapshot = CreateSnapshot(
            seller: RegularKarnatakaSeller,
            buyer: WalkInBuyer,
            lines: [line],
            totals: new InvoiceDocumentTotals(100m, 0m, line.TaxComponents, 18m, 0m, 118m));

        sale.AttachInvoiceDocument(snapshot, ReturnPeriod);

        var outwardLine = Assert.Single(sale.GstOutwardLines);
        Assert.Equal(sale.Id, outwardLine.SaleId);
        Assert.Throws<InvalidOperationException>(() => sale.AttachInvoiceDocument(snapshot, ReturnPeriod));
        Assert.Single(sale.GstOutwardLines);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static IssuedInvoiceSnapshot CreateSnapshot(
        InvoiceSeller seller,
        InvoiceBuyer buyer,
        IReadOnlyList<InvoiceDocumentLine> lines,
        InvoiceDocumentTotals totals,
        int version = IssuedInvoiceSnapshot.CurrentVersion,
        InvoiceDocumentType documentType = InvoiceDocumentType.TaxInvoice,
        string seriesCode = "A",
        string placeOfSupplyCode = "29",
        string placeOfSupplyName = "Karnataka",
        bool isInterstate = false) =>
#pragma warning restore IB1004
        new(
            version,
            documentType,
            IssuedAt,
            DocDate,
            2026,
            seriesCode,
            "A/2627/000001",
            seller,
            buyer,
            placeOfSupplyCode,
            placeOfSupplyName,
            isInterstate,
            ReverseCharge: false,
            lines,
            totals,
            [],
            InvoiceSignatureMode.AuthorisedSignatory,
            "component-split/1");

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static InvoiceDocumentLine CreateLine(
        int lineNumber,
        string description,
        string? hsnOrSac,
        string uom,
        decimal quantity,
        decimal taxableValue,
        decimal ratePercent,
        bool isExempt,
        IReadOnlyList<InvoiceTaxComponent> components,
        decimal lineTotal,
        GstSupplyClass? supplyClass) =>
#pragma warning restore IB1004
        new(
            lineNumber,
            description,
            hsnOrSac,
            uom,
            quantity,
            taxableValue,
            0m,
            taxableValue,
            ratePercent,
            isExempt,
            components,
            lineTotal,
            supplyClass);
}
