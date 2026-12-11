using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

/// <summary>Builds Table 4A (B2B regular outward taxable invoices to registered buyers).</summary>
public static class Gstr1B2bSectionBuilder
{
#pragma warning disable CA1062 // An explicit null guard on documents would change exception behavior.
    public static IReadOnlyList<Gstr1B2bInvoice> Build(IReadOnlyList<ClassifiedGstr1Document> documents)
    {
        var results = new List<Gstr1B2bInvoice>();

        foreach (var doc in documents)
        {
            if (doc.IsCancelled
                || doc.DocKind != GstDocumentKind.Invoice
                || !doc.IsRegisteredBuyer
                || doc.AlreadyReportedInIff)
            {
                continue;
            }

            var items = BuildRateItems(doc.Lines);
            if (items.Count == 0)
            {
                continue;
            }

            results.Add(new Gstr1B2bInvoice(
                doc.BuyerGstin!,
                doc.RecipientName,
                doc.DocNumber,
                doc.DocDate,
                doc.DocumentValue,
                doc.PlaceOfSupply,
                doc.ReverseCharge,
                "R",
                doc.CarriedForwardFrom,
                items));
        }

        return results
            .OrderBy(inv => inv.RecipientGstin, StringComparer.Ordinal)
            .ThenBy(inv => inv.InvoiceDate)
            .ThenBy(inv => inv.InvoiceNumber, StringComparer.Ordinal)
            .ToArray();
    }
#pragma warning restore CA1062

    internal static IReadOnlyList<Gstr1RateItem> BuildRateItems(
        IReadOnlyList<ClassifiedGstr1Line> lines,
        bool negate = false)
    {
        var sign = negate ? -1m : 1m;
        return lines
            .Where(line => line.SupplyClass == GstSupplyClass.Taxable)
            .GroupBy(line => line.RatePercent)
            .OrderBy(group => group.Key)
            .Select(group => new Gstr1RateItem(
                group.Key,
                sign * group.Sum(l => l.TaxableValue),
                sign * group.Sum(l => l.Igst),
                sign * group.Sum(l => l.Cgst),
                sign * group.Sum(l => l.SgstUtgst),
                sign * group.Sum(l => l.Cess)))
            .Where(item => item.TaxableValue != 0m
                || item.Igst != 0m
                || item.Cgst != 0m
                || item.SgstUtgst != 0m
                || item.Cess != 0m)
            .ToArray();
    }
}
