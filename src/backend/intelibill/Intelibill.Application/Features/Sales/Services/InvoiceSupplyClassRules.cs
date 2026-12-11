using ErrorOr;
using Intelibill.Application.Common.Errors;
using Errors = Intelibill.Application.Common.Errors.Errors;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Services;

/// <summary>Resolves and validates line-level GST supply classification rules for issued invoices.</summary>
public static class InvoiceSupplyClassRules
{
#pragma warning disable CA1062 // An explicit null guard on line would change exception behavior.
    public static GstSupplyClass ResolveFor(
        SaleItem line,
        IReadOnlyDictionary<Guid, GstSupplyClass>? supplyClasses)
    {
        var key = line.LineType == SaleLineType.Service ? line.ServiceId : line.ItemId;
        if (key is { } id && supplyClasses?.TryGetValue(id, out var supplyClass) == true)
        {
            return supplyClass;
        }

        return GstSupplyClass.Taxable;
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on lines and seller would change exception behavior.
    public static ErrorOr<Success> Check(
        InvoiceSeller seller,
        IReadOnlyList<SaleItem> lines,
        IReadOnlyDictionary<Guid, GstSupplyClass>? supplyClasses)
    {
        if (seller.TaxRegime != TaxRegime.Regular)
        {
            return Result.Success;
        }

        var missingClass = new List<AffectedSaleLine>();
        var rateMismatch = new List<AffectedSaleLine>();

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var supplyClass = ResolveFor(line, supplyClasses);
            if (supplyClass == GstSupplyClass.Taxable && line.TaxRatePercent == 0m)
            {
                missingClass.Add(new AffectedSaleLine(i + 1, line.LineName, line.LineCode));
            }
            else if (supplyClass != GstSupplyClass.Taxable && (line.TaxRatePercent != 0m || line.TaxAmount != 0m))
            {
                rateMismatch.Add(new AffectedSaleLine(i + 1, line.LineName, line.LineCode));
            }
        }

        if (missingClass.Count > 0)
        {
            return Errors.Invoice.SupplyClassRequired.WithAffectedLines(missingClass);
        }

        if (rateMismatch.Count > 0)
        {
            return Errors.Invoice.SupplyClassRateMismatch.WithAffectedLines(rateMismatch);
        }

        return Result.Success;
    }
#pragma warning restore CA1062
}
