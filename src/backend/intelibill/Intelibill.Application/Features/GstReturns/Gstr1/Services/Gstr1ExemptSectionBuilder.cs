using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

/// <summary>
/// Builds Table 8 (nil-rated, exempt and non-GST outward supplies), including non-taxable lines on mixed
/// Invoice-cum-Bill-of-Supply documents and netted non-taxable credit-note lines.
/// </summary>
public static class Gstr1ExemptSectionBuilder
{
    private static readonly string[] CanonicalOrder = ["INTRB2B", "INTRAB2B", "INTRB2C", "INTRAB2C"];

#pragma warning disable CA1062 // An explicit null guard on documents would change exception behavior.
    public static IReadOnlyList<Gstr1NilRow> Build(IReadOnlyList<ClassifiedGstr1Document> documents)
    {
        var buckets = new Dictionary<string, NilAccumulator>(StringComparer.Ordinal);

        foreach (var doc in documents)
        {
            if (doc.IsCancelled)
            {
                continue;
            }

            var supplyType = SupplyTypeOf(doc.IsInterstate, doc.IsRegisteredBuyer);
            foreach (var line in doc.Lines)
            {
                if (line.SupplyClass == GstSupplyClass.Taxable)
                {
                    continue;
                }

                if (!buckets.TryGetValue(supplyType, out var acc))
                {
                    acc = new NilAccumulator();
                    buckets[supplyType] = acc;
                }

                switch (line.SupplyClass)
                {
                    case GstSupplyClass.NilRated:
                        acc.NilRated += line.TaxableValue;
                        break;
                    case GstSupplyClass.Exempt:
                        acc.Exempt += line.TaxableValue;
                        break;
                    case GstSupplyClass.NonGst:
                        acc.NonGst += line.TaxableValue;
                        break;
                }
            }
        }

        var rows = new List<Gstr1NilRow>();
        foreach (var supplyType in CanonicalOrder)
        {
            if (buckets.TryGetValue(supplyType, out var acc) && !acc.IsZero)
            {
                rows.Add(new Gstr1NilRow(supplyType, acc.NilRated, acc.Exempt, acc.NonGst));
            }
        }

        return rows;
    }
#pragma warning restore CA1062

    private static string SupplyTypeOf(bool isInterstate, bool isRegisteredBuyer) =>
        (isInterstate, isRegisteredBuyer) switch
        {
            (true, true) => "INTRB2B",
            (false, true) => "INTRAB2B",
            (true, false) => "INTRB2C",
            (false, false) => "INTRAB2C",
        };

    private sealed class NilAccumulator
    {
        public decimal NilRated { get; set; }
        public decimal Exempt { get; set; }
        public decimal NonGst { get; set; }

        public bool IsZero => NilRated == 0m && Exempt == 0m && NonGst == 0m;
    }
}
