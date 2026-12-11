using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Services;

public class InvoiceErrorLineMetadataTests
{
    private static readonly DateTimeOffset IssuedAt = new(2026, 7, 15, 10, 0, 0, TimeSpan.FromHours(5.5));
    private static readonly Guid Actor = Guid.NewGuid();
    private const string KarnatakaSeller = "29AAPFU0939F1ZR";

    [Fact]
    public void HsnRequired_ReportsAllOffendingLinesWithOneBasedIndexes()
    {
        var shop = CreateShop(TaxRegime.Regular, KarnatakaSeller);
        var lines = new[]
        {
            Line("Laptop", "BC-1", 100m, 18m, hsn: "8471"),
            Line("Sample No HSN", "BC-2", 200m, 18m, hsn: null),
            Line("Short HSN Cable", "BC-3", 50m, 18m, hsn: "84"),
        };

        var result = Build(shop, lines);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Invoice.HsnRequired.Code, result.FirstError.Code);
#pragma warning disable xUnit2032 // Keep the original assertion and its failure diagnostics.
        var affected = Assert.IsAssignableFrom<IReadOnlyList<AffectedSaleLine>>(
#pragma warning restore xUnit2032
            result.FirstError.Metadata?[ErrorLineMetadata.Key]);
        Assert.Equal(
            [new AffectedSaleLine(2, "Sample No HSN", "BC-2"), new AffectedSaleLine(3, "Short HSN Cable", "BC-3")],
            affected);
    }

    [Fact]
    public void SupplyClassRequired_ReportsEveryZeroPercentTaxableLine()
    {
        var shop = CreateShop(TaxRegime.Regular, KarnatakaSeller);
        var lines = new[]
        {
            Line("Rice Bag", "BC-R1", 100m, 0m, hsn: "1006"),
            Line("Laptop", "BC-L1", 500m, 18m, hsn: "8471"),
            Line("Salt Pack", "BC-S1", 20m, 0m, hsn: "2501"),
        };

        var result = Build(shop, lines, [GstSupplyClass.Taxable, GstSupplyClass.Taxable, GstSupplyClass.Taxable]);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Invoice.SupplyClassRequired.Code, result.FirstError.Code);
#pragma warning disable xUnit2032 // Keep the original assertion and its failure diagnostics.
        var affected = Assert.IsAssignableFrom<IReadOnlyList<AffectedSaleLine>>(
#pragma warning restore xUnit2032
            result.FirstError.Metadata?[ErrorLineMetadata.Key]);
        Assert.Equal(
            [new AffectedSaleLine(1, "Rice Bag", "BC-R1"), new AffectedSaleLine(3, "Salt Pack", "BC-S1")],
            affected);
    }

    [Fact]
    public void CompositionCannotCollectTax_ReportsEveryTaxedLine()
    {
        var shop = CreateShop(TaxRegime.Composition, KarnatakaSeller);
        var lines = new[]
        {
            Line("Untaxed Item", "BC-0", 100m, 0m, hsn: "8471"),
            Line("Taxed Item", "BC-1", 100m, 18m, hsn: "8471"),
        };

        var result = Build(shop, lines);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Invoice.CompositionCannotCollectTax.Code, result.FirstError.Code);
#pragma warning disable xUnit2032 // Keep the original assertion and its failure diagnostics.
        var affected = Assert.IsAssignableFrom<IReadOnlyList<AffectedSaleLine>>(
#pragma warning restore xUnit2032
            result.FirstError.Metadata?[ErrorLineMetadata.Key]);
        Assert.Equal([new AffectedSaleLine(2, "Taxed Item", "BC-1")], affected);
    }

    private static Shop CreateShop(TaxRegime regime, string gstin)
    {
        var shop = Shop.Create("Main Shop", "42 MG Road", "Bengaluru", "Karnataka", "560001", null, null, gstin);
        var declared = shop.DeclareTaxProfile(
            "Main Shop Pvt Ltd", "29", regime, gstin, null, EInvoiceStatus.BelowThreshold, Actor, IssuedAt);
        Assert.False(declared.IsError);
        return shop;
    }

    private static SaleLineInput Line(string name, string barcode, decimal taxable, decimal rate, string? hsn)
    {
        var tax = decimal.Round(taxable * rate / 100m, 2, MidpointRounding.AwayFromZero);
        return new(
            Guid.Empty, SaleLineType.Goods, Guid.NewGuid(), Guid.NewGuid(), null, name, barcode, 1m, 1m,
            taxable, taxable, rate, false, false,
            PreTaxAmountBeforeDiscount: taxable, TaxableAmount: taxable, TaxAmount: tax, TotalAmount: taxable + tax,
            HsnCode: hsn);
    }

    private static ErrorOr.ErrorOr<IssuedInvoiceSnapshot> Build(
        Shop shop,
        SaleLineInput[] lines,
        GstSupplyClass[]? supplyClasses = null)
    {
        var total = lines.Sum(l => l.TotalAmount!.Value);
        var sale = Sale.Record(
            shop.Id, Actor, "key", "hash", "A/2627/000001", lines,
            null, null, null, PaymentMethod.Cash, total, 0m, IssuedAt, BusinessDay.InDefaultZone(IssuedAt));
        Assert.False(sale.IsError);

        var profile = InvoiceSellerProfileCapture.Capture(shop, null);
        Assert.False(profile.IsError);

        Dictionary<Guid, GstSupplyClass>? classMap = null;
        if (supplyClasses is not null)
        {
            classMap = [];
            for (var i = 0; i < lines.Length && i < supplyClasses.Length; i++)
            {
                if (lines[i].ItemId is { } id)
                {
                    classMap[id] = supplyClasses[i];
                }
            }
        }

        return InvoiceDocumentBuilder.Build(
            new InvoiceIssueContext(profile.Value, null, null, IssuedAt, FiscalYear.ForDate(IssuedAt), SupplyClasses: classMap),
            sale.Value);
    }
}
