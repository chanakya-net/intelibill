using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

/// <summary>
/// Builds Table 5A (B2CL large interstate unregistered invoices) and Table 7 (B2CS aggregated unregistered
/// supplies net of unregistered non-B2CL credit notes).
/// </summary>
public static class Gstr1B2cSectionBuilder
{
#pragma warning disable CA1062 // An explicit null guard on documents would change exception behavior.
    public static IReadOnlyList<Gstr1B2clInvoice> BuildB2cl(IReadOnlyList<ClassifiedGstr1Document> documents)
    {
        var results = new List<Gstr1B2clInvoice>();

        foreach (var doc in documents)
        {
            if (doc.IsCancelled
                || doc.DocKind != GstDocumentKind.Invoice
                || doc.IsRegisteredBuyer
                || !doc.IsB2cl)
            {
                continue;
            }

            var items = Gstr1B2bSectionBuilder.BuildRateItems(doc.Lines);
            if (items.Count == 0)
            {
                continue;
            }

            results.Add(new Gstr1B2clInvoice(
                doc.DocNumber,
                doc.DocDate,
                doc.DocumentValue,
                doc.PlaceOfSupply,
                doc.CarriedForwardFrom,
                items));
        }

        return results
            .OrderBy(inv => inv.PlaceOfSupply, StringComparer.Ordinal)
            .ThenBy(inv => inv.InvoiceDate)
            .ThenBy(inv => inv.InvoiceNumber, StringComparer.Ordinal)
            .ToArray();
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on documents would change exception behavior.
    public static IReadOnlyList<Gstr1B2csRow> BuildB2cs(IReadOnlyList<ClassifiedGstr1Document> documents)
    {
        var buckets = new Dictionary<(string SupplyType, string Pos, decimal Rate), B2csAccumulator>();

        foreach (var doc in documents)
        {
            if (doc.IsCancelled || doc.IsRegisteredBuyer || doc.IsB2cl)
            {
                continue;
            }

            if (doc.DocKind is not (GstDocumentKind.Invoice or GstDocumentKind.CreditNote))
            {
                continue;
            }

            var supplyType = doc.IsInterstate ? "INTER" : "INTRA";
            foreach (var line in doc.Lines)
            {
                if (line.SupplyClass != GstSupplyClass.Taxable)
                {
                    continue;
                }

                var key = (supplyType, doc.PlaceOfSupply, line.RatePercent);
                if (!buckets.TryGetValue(key, out var acc))
                {
                    acc = new B2csAccumulator();
                    buckets[key] = acc;
                }

                // Credit-note lines already carry negative values in gst_outward_lines, so direct addition nets them.
                acc.TaxableValue += line.TaxableValue;
                acc.Igst += line.Igst;
                acc.Cgst += line.Cgst;
                acc.SgstUtgst += line.SgstUtgst;
                acc.Cess += line.Cess;
            }
        }

        return buckets
            .Where(pair => !pair.Value.IsZero)
            .OrderBy(pair => pair.Key.SupplyType, StringComparer.Ordinal)
            .ThenBy(pair => pair.Key.Pos, StringComparer.Ordinal)
            .ThenBy(pair => pair.Key.Rate)
            .Select(pair => new Gstr1B2csRow(
                pair.Key.SupplyType,
                "OE",
                pair.Key.Pos,
                pair.Key.Rate,
                pair.Value.TaxableValue,
                pair.Value.Igst,
                pair.Value.Cgst,
                pair.Value.SgstUtgst,
                pair.Value.Cess))
            .ToArray();
    }
#pragma warning restore CA1062

    private sealed class B2csAccumulator
    {
        public decimal TaxableValue { get; set; }
        public decimal Igst { get; set; }
        public decimal Cgst { get; set; }
        public decimal SgstUtgst { get; set; }
        public decimal Cess { get; set; }

        public bool IsZero =>
            TaxableValue == 0m && Igst == 0m && Cgst == 0m && SgstUtgst == 0m && Cess == 0m;
    }
}
