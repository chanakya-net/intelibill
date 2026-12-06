using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Unit.Tests.ValueObjects;

public class InvoiceDocumentLinesTests
{
    [Theory]
    [InlineData(GstSupplyClass.Taxable, false)]
    [InlineData(GstSupplyClass.NilRated, true)]
    [InlineData(GstSupplyClass.Exempt, true)]
    [InlineData(GstSupplyClass.NonGst, true)]
    public void SupplyClassOf_V3Snapshot_ReturnsFrozenClassAndNeedsNoReview(
        GstSupplyClass supplyClass,
        bool isExempt)
    {
        var line = MakeLine(isExempt, supplyClass, Guid.NewGuid());
        var document = MakeDocument(version: 3, line);

        Assert.Equal(supplyClass, InvoiceDocumentLines.SupplyClassOf(document, line));
        Assert.False(InvoiceDocumentLines.NeedsClassReview(document, line));
    }

    [Fact]
    public void SupplyClassOf_V2ExemptLine_ReturnsExemptAndFlagsReview()
    {
        var line = MakeLine(isExempt: true, supplyClass: null, saleItemId: null);
        var document = MakeDocument(version: 2, line);

        Assert.Equal(GstSupplyClass.Exempt, InvoiceDocumentLines.SupplyClassOf(document, line));
        Assert.True(InvoiceDocumentLines.NeedsClassReview(document, line));
    }

    [Fact]
    public void SupplyClassOf_V2TaxableLine_ReturnsTaxableAndNeedsNoReview()
    {
        var line = MakeLine(isExempt: false, supplyClass: null, saleItemId: null);
        var document = MakeDocument(version: 2, line);

        Assert.Equal(GstSupplyClass.Taxable, InvoiceDocumentLines.SupplyClassOf(document, line));
        Assert.False(InvoiceDocumentLines.NeedsClassReview(document, line));
    }

    private static InvoiceDocumentLine MakeLine(bool isExempt, GstSupplyClass? supplyClass, Guid? saleItemId) =>
        new(
            1,
            "Sample",
            "8471",
            "NOS",
            1m,
            100m,
            0m,
            100m,
            isExempt ? 0m : 18m,
            isExempt,
            [],
            isExempt ? 100m : 118m,
            supplyClass,
            saleItemId);

    private static IssuedInvoiceSnapshot MakeDocument(int version, InvoiceDocumentLine line) =>
        new(
            version,
            InvoiceDocumentType.TaxInvoice,
            new DateTimeOffset(2026, 11, 3, 10, 0, 0, TimeSpan.Zero),
            new DateOnly(2026, 11, 3),
            2026,
            "A",
            "A/2627/000001",
            new InvoiceSeller("Shop", "Shop", "Addr", "29", "Karnataka", "29AAPFU0939F1ZR", TaxRegime.Regular),
            new InvoiceBuyer(null, null, null, null, null, null),
            "29",
            "Karnataka",
            false,
            false,
            [line],
            new InvoiceDocumentTotals(100m, 0m, [], 0m, 0m, 100m),
            [],
            InvoiceSignatureMode.AuthorisedSignatory,
            "component-split/1");
}
