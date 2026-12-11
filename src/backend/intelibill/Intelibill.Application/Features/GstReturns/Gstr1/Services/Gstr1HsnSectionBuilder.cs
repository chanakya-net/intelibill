using Intelibill.Application.Features.GstReturns.Gstr1.Model;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

/// <summary>
/// Builds Table 12 HSN/SAC summaries split into <c>hsn_b2b</c> (registered buyers) and <c>hsn_b2c</c>
/// (unregistered buyers). Credit notes carry negative values and reduce net quantity, taxable value and tax;
/// services (SAC starting with <c>99</c> or UQC <c>NA</c>) report <c>uqc = "NA"</c> and <c>qty = 0</c>.
/// </summary>
public static class Gstr1HsnSectionBuilder
{
#pragma warning disable CA1062 // An explicit null guard on documents would change exception behavior.
    public static (IReadOnlyList<Gstr1HsnRow> B2b, IReadOnlyList<Gstr1HsnRow> B2c) Build(
        IReadOnlyList<ClassifiedGstr1Document> documents)
    {
        var b2bBuckets = new Dictionary<HsnKey, HsnAccumulator>();
        var b2cBuckets = new Dictionary<HsnKey, HsnAccumulator>();

        foreach (var doc in documents)
        {
            if (doc.IsCancelled)
            {
                continue;
            }

            var target = doc.IsRegisteredBuyer ? b2bBuckets : b2cBuckets;
            AccumulateDocument(doc, target);
        }

        return (Materialize(b2bBuckets), Materialize(b2cBuckets));
    }
#pragma warning restore CA1062

    private static void AccumulateDocument(
        ClassifiedGstr1Document doc,
        Dictionary<HsnKey, HsnAccumulator> buckets)
    {
        foreach (var line in doc.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.HsnSac))
            {
                continue;
            }

            var isService = IsServiceLine(line.HsnSac, line.Uqc);
            var uqc = isService ? "NA" : NormalizeUqc(line.Uqc);
            var quantity = isService ? 0m : line.Quantity;

            var key = new HsnKey(line.HsnSac, uqc, line.RatePercent);
            if (!buckets.TryGetValue(key, out var acc))
            {
                acc = new HsnAccumulator();
                buckets[key] = acc;
            }

            acc.Quantity += quantity;
            acc.TaxableValue += line.TaxableValue;
            acc.Igst += line.Igst;
            acc.Cgst += line.Cgst;
            acc.SgstUtgst += line.SgstUtgst;
            acc.Cess += line.Cess;
        }
    }

    private static Gstr1HsnRow[] Materialize(Dictionary<HsnKey, HsnAccumulator> buckets) =>
        buckets
            .Where(pair => !pair.Value.IsZero)
            .OrderBy(pair => pair.Key.HsnSac, StringComparer.Ordinal)
            .ThenBy(pair => pair.Key.Uqc, StringComparer.Ordinal)
            .ThenBy(pair => pair.Key.RatePercent)
            .Select(pair => new Gstr1HsnRow(
                pair.Key.HsnSac,
                string.Empty,
                pair.Key.Uqc,
                pair.Value.Quantity,
                pair.Key.RatePercent,
                pair.Value.TaxableValue,
                pair.Value.Igst,
                pair.Value.Cgst,
                pair.Value.SgstUtgst,
                pair.Value.Cess))
            .ToArray();

    private static bool IsServiceLine(string hsnSac, string uqc) =>
        hsnSac.StartsWith("99", StringComparison.Ordinal)
        || string.Equals(uqc?.Trim(), "NA", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeUqc(string? uqc) =>
        string.IsNullOrWhiteSpace(uqc) ? "OTH" : uqc.Trim().ToUpperInvariant();

    private readonly record struct HsnKey(string HsnSac, string Uqc, decimal RatePercent);

    private sealed class HsnAccumulator
    {
        public decimal Quantity { get; set; }
        public decimal TaxableValue { get; set; }
        public decimal Igst { get; set; }
        public decimal Cgst { get; set; }
        public decimal SgstUtgst { get; set; }
        public decimal Cess { get; set; }

        public bool IsZero =>
            Quantity == 0m
            && TaxableValue == 0m
            && Igst == 0m
            && Cgst == 0m
            && SgstUtgst == 0m
            && Cess == 0m;
    }
}
