using ErrorOr;
using Errors = Intelibill.Application.Common.Errors.Errors;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Services;

/// <summary>Resolves and validates line-level GST supply classification rules for issued invoices.</summary>
public static class InvoiceSupplyClassRules
{
    public static GstSupplyClass ResolveFor(
        SaleItem line,
        IReadOnlyDictionary<Guid, GstSupplyClass>? supplyClasses)
    {
        var key = line.LineType == SaleLineType.Service ? line.ServiceId : line.ItemId;
        if (key is { } id && supplyClasses?.TryGetValue(id, out var supplyClass) == true)
            return supplyClass;

        return GstSupplyClass.Taxable;
    }

    public static ErrorOr<Success> Check(
        InvoiceSeller seller,
        IReadOnlyList<SaleItem> lines,
        IReadOnlyDictionary<Guid, GstSupplyClass>? supplyClasses)
    {
        if (seller.TaxRegime != TaxRegime.Regular)
            return Result.Success;

        foreach (var line in lines)
        {
            var supplyClass = ResolveFor(line, supplyClasses);
            if (supplyClass == GstSupplyClass.Taxable && line.TaxRatePercent == 0m)
                return Errors.Invoice.SupplyClassRequired;

            if (supplyClass != GstSupplyClass.Taxable && (line.TaxRatePercent != 0m || line.TaxAmount != 0m))
                return Errors.Invoice.SupplyClassRateMismatch;
        }

        return Result.Success;
    }
}
