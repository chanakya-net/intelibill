using System.Text.Json;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Services;

public partial class InvoiceDocumentBuilderTests
{
    private static GstSupplyClass[] Classes(params GstSupplyClass[] classes) => classes;

    private static void AssertComponents(
        IssuedInvoiceSnapshot document,
        params (TaxComponentKind Kind, decimal Rate, decimal Amount)[] expected) =>
        Assert.Equal(expected, document.Totals.Components.Select(c => (c.Kind, c.RatePercent, c.Amount)));

    private static Shop RegularShop() => Shop(TaxRegime.Regular, "29", KarnatakaSeller);

    private static Shop Shop(TaxRegime regime, string stateCode, string? gstin, EInvoiceStatus eInvoice = EInvoiceStatus.BelowThreshold)
    {
        var shop = global::Intelibill.Domain.Entities.Shop.Create(
            "Main Shop",
            "42 MG Road",
            "Bengaluru",
            "Karnataka",
            "560001",
            null,
            null,
            gstin);
        var declared = shop.DeclareTaxProfile("Main Shop Pvt Ltd", stateCode, regime, gstin, null, eInvoice, Actor, IssuedAt);
        Assert.False(declared.IsError, declared.IsError ? declared.FirstError.Code : null);
        return shop;
    }

    private static SaleLineInput Taxable(decimal taxable, decimal rate, string? hsn = "8471")
    {
        var tax = decimal.Round(taxable * rate / 100m, 2, MidpointRounding.AwayFromZero);
        return Line(taxable, rate, tax, hsn: hsn);
    }

    private static SaleLineInput Untaxed(decimal value) => Line(value, 0m, 0m);

    private static SaleLineInput Line(decimal taxable, decimal rate, decimal tax, decimal? total = null, string? hsn = "8471") =>
        new(
            Guid.Empty,
            SaleLineType.Goods,
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            "Item",
            "CODE",
            1m,
            1m,
            taxable,
            taxable,
            rate,
            false,
            false,
            PreTaxAmountBeforeDiscount: taxable, TaxableAmount: taxable, TaxAmount: tax, TotalAmount: total ?? taxable + tax, HsnCode: hsn);

    private static SaleLineInput Service(decimal taxable, decimal rate)
    {
        var tax = decimal.Round(taxable * rate / 100m, 2, MidpointRounding.AwayFromZero);
        return new(Guid.Empty, SaleLineType.Service, null, null, Guid.NewGuid(), "Repair", "SVC", 1m, 0m, taxable, 0m, rate, false, false,
            PreTaxAmountBeforeDiscount: taxable, TaxableAmount: taxable, TaxAmount: tax, TotalAmount: taxable + tax, HsnCode: "998719");
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static ErrorOr.ErrorOr<IssuedInvoiceSnapshot> Build(
        Shop shop,
        IReadOnlyList<SaleLineInput> lines,
        string? placeOfSupply = null,
        Customer? customer = null,
        decimal? paidOverride = null,
        GstSupplyClass[]? supplyClasses = null,
        AggregateTurnoverBand? turnoverBand = null,
        string? hsnOverride = null)
#pragma warning restore IB1004
    {
        var effectiveLines = hsnOverride is null
            ? lines
            : lines.Select(line => line with { HsnCode = hsnOverride }).ToList();
        var total = paidOverride ?? effectiveLines.Sum(l => l.TotalAmount!.Value);
        var sale = Sale.Record(
            shop.Id,
            Actor,
            "key",
            "hash",
            "A/2627/000001",
            effectiveLines,
            customer?.Id,
            customer?.Name,
            customer?.PhoneNumber,
            PaymentMethod.Cash,
            total,
            0m,
            IssuedAt,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(IssuedAt));
        Assert.False(sale.IsError, sale.IsError ? sale.FirstError.Code : null);

        var profile = InvoiceSellerProfileCapture.Capture(shop, turnoverBand);
        Assert.False(profile.IsError, profile.IsError ? profile.FirstError.Code : null);

        Dictionary<Guid, GstSupplyClass>? classMap = null;
        if (supplyClasses is not null)
        {
            classMap = [];
            for (var i = 0; i < effectiveLines.Count && i < supplyClasses.Length; i++)
            {
                var key = effectiveLines[i].LineType == SaleLineType.Service
                    ? effectiveLines[i].ServiceId
                    : effectiveLines[i].ItemId;
                if (key is { } id)
                {
                    classMap[id] = supplyClasses[i];
                }
            }
        }

        return InvoiceDocumentBuilder.Build(
            new InvoiceIssueContext(
                profile.Value,
                customer,
                placeOfSupply,
                IssuedAt,
                FiscalYear.ForDate(IssuedAt),
                SupplyClasses: classMap),
            sale.Value);
    }
}
