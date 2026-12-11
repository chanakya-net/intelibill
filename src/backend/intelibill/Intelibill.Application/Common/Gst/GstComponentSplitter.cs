using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Common.Gst;

public static class GstComponentSplitter
{
    /// <summary>
    /// <c>component-split/1</c>: intrastate tax splits into equal-rate central and state (or UT)
    /// halves, the odd paisa going to CGST; interstate tax is IGST at the full rate.
    /// </summary>
    public static IReadOnlyList<InvoiceTaxComponent> SplitTax(
        decimal taxableValue,
        decimal ratePercent,
        decimal taxAmount,
        bool isInterstate,
        bool unionTerritoryTax)
    {
        if (isInterstate)
        {
            return [new InvoiceTaxComponent(TaxComponentKind.Igst, ratePercent, taxableValue, taxAmount)];
        }

        var halfRate = ratePercent / 2m;
        var central = decimal.Round(taxAmount / 2m, 2, MidpointRounding.AwayFromZero);
        return
        [
            new InvoiceTaxComponent(TaxComponentKind.Cgst, halfRate, taxableValue, central),
            new InvoiceTaxComponent(
                unionTerritoryTax ? TaxComponentKind.Utgst : TaxComponentKind.Sgst,
                halfRate,
                taxableValue,
                taxAmount - central),
        ];
    }
}
