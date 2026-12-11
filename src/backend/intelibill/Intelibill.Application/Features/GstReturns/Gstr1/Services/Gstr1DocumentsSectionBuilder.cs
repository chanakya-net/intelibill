using System.Globalization;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

public sealed record Gstr1DocumentsBuildResult(
    IReadOnlyList<Gstr1DocumentSeries> Series,
    int GapCount,
    IReadOnlyList<string> GapSamples);

/// <summary>
/// Builds Table 13 (documents issued during the tax period) for outward invoices (<c>doc_num = 1</c>) and
/// credit notes (<c>doc_num = 5</c>), including expired offline leases and cancelled documents, and reports
/// any unexplained numbering gaps.
/// </summary>
public static class Gstr1DocumentsSectionBuilder
{
    public const int OutwardInvoiceDocNum = 1;
    public const string OutwardInvoiceDocType = "Invoices for outward supply";
    public const int CreditNoteDocNum = 5;
    public const string CreditNoteDocType = "Credit Note";

#pragma warning disable CA1062 // An explicit null guard on documents and expiredLeases would change exception behavior.
    public static Gstr1DocumentsBuildResult Build(
        IReadOnlyList<ClassifiedGstr1Document> documents,
        IReadOnlyList<Gstr1ExpiredLeaseFact> expiredLeases)
    {
        var keys = CollectSeriesKeys(documents, expiredLeases);
        var results = new List<Gstr1DocumentSeries>(keys.Count);
        var totalGaps = 0;
        var gapSamples = new List<string>();

        foreach (var key in keys)
        {
            var docsInSeries = documents
                .Where(d => d.DocKind == key.DocKind
                    && string.Equals(d.DocSeries, key.Series, StringComparison.Ordinal)
                    && d.FiscalYearStart == key.FiscalYearStart)
                .ToArray();

            var leasesInSeries = key.DocKind == GstDocumentKind.Invoice
                ? expiredLeases
                    .Where(l => string.Equals(l.Series, key.Series, StringComparison.Ordinal)
                        && l.FiscalYearStart == key.FiscalYearStart)
                    .ToArray()
                : [];

            var (row, gaps, sample) = BuildSeriesRow(key, docsInSeries, leasesInSeries);
            if (row is not null)
            {
                results.Add(row);
            }

            if (gaps > 0)
            {
                totalGaps += gaps;
                if (sample is not null && gapSamples.Count < 5)
                {
                    gapSamples.Add(sample);
                }
            }
        }

        return new Gstr1DocumentsBuildResult(results, totalGaps, gapSamples);
    }
#pragma warning restore CA1062

    private static List<SeriesKey> CollectSeriesKeys(
        IReadOnlyList<ClassifiedGstr1Document> documents,
        IReadOnlyList<Gstr1ExpiredLeaseFact> expiredLeases)
    {
        var set = new HashSet<SeriesKey>();
        foreach (var doc in documents)
        {
            if (doc.DocKind is GstDocumentKind.Invoice or GstDocumentKind.CreditNote)
            {
                set.Add(new SeriesKey(doc.DocKind, doc.DocSeries, doc.FiscalYearStart));
            }
        }

        foreach (var lease in expiredLeases)
        {
            set.Add(new SeriesKey(GstDocumentKind.Invoice, lease.Series, lease.FiscalYearStart));
        }

        return set
            .OrderBy(k => DocNumOf(k.DocKind))
            .ThenBy(k => k.FiscalYearStart)
            .ThenBy(k => k.Series, StringComparer.Ordinal)
            .ToList();
    }

    private static (Gstr1DocumentSeries? Row, int Gaps, string? GapSample) BuildSeriesRow(
        SeriesKey key,
        ClassifiedGstr1Document[] docs,
        Gstr1ExpiredLeaseFact[] leases)
    {
        if (docs.Length == 0 && leases.Length == 0)
        {
            return (null, 0, null);
        }

        var docNum = DocNumOf(key.DocKind);
        var docType = DocTypeOf(key.DocKind);
        var parsedDocs = docs.Select(d => (Doc: d, Parsed: TryParseNumber(d.DocNumber))).ToArray();
        var canUseNumericRange = parsedDocs.All(item => item.Parsed is not null);

        if (canUseNumericRange)
        {
            return BuildNumericSeriesRow(key, docNum, docType, parsedDocs, leases);
        }

        var ordered = docs.OrderBy(d => d.DocNumber, StringComparer.Ordinal).ToArray();
        var cancelled = ordered.Count(d => d.IsCancelled);
        var total = ordered.Length;
        var net = total - cancelled;
        var row = new Gstr1DocumentSeries(
            docNum,
            docType,
            key.Series,
            ordered[0].DocNumber,
            ordered[^1].DocNumber,
            total,
            cancelled,
            net);
        return (row, 0, null);
    }

    // A series row covers only numbers this period accounts for: documents issued in it and the unused tail of
    // leases that expired in it. Any other number inside the span may still be in use elsewhere (an open offline
    // lease, or a later month), so it is reported as a gap warning and never counted as cancelled.
    private static (Gstr1DocumentSeries? Row, int Gaps, string? GapSample) BuildNumericSeriesRow(
        SeriesKey key,
        int docNum,
        string docType,
        (ClassifiedGstr1Document Doc, ParsedNumber? Parsed)[] parsedDocs,
        Gstr1ExpiredLeaseFact[] leases)
    {
        var prefix = parsedDocs.Length > 0 ? parsedDocs[0].Parsed!.Prefix : leases[0].Prefix;
        var padding = parsedDocs.Length > 0 ? parsedDocs[0].Parsed!.Padding : leases[0].Padding;
        var issuedCounters = parsedDocs.Select(item => item.Parsed!.Counter).ToHashSet();
        var cancelledCounters = parsedDocs.Where(item => item.Doc.IsCancelled).Select(item => item.Parsed!.Counter).ToHashSet();
        var unusedLeaseCounters = UnusedLeaseCounters(leases, issuedCounters);
        var accounted = issuedCounters.Union(unusedLeaseCounters).ToArray();
        if (accounted.Length == 0)
        {
            return (null, 0, null);
        }

        var minCounter = accounted.Min();
        var maxCounter = accounted.Max();
        var gaps = maxCounter - minCounter + 1 - accounted.Length;
        var cancelled = cancelledCounters.Count + unusedLeaseCounters.Count;
        var from = FormatNumber(prefix, minCounter, padding);
        var to = FormatNumber(prefix, maxCounter, padding);
        var gapSample = gaps > 0 ? $"{key.Series} ({from}..{to})" : null;

        var row = new Gstr1DocumentSeries(
            docNum,
            docType,
            key.Series,
            from,
            to,
            accounted.Length,
            cancelled,
            accounted.Length - cancelled);
        return (row, gaps, gapSample);
    }

    // A device issues lease numbers in order, so the numbers past its used count were never issued.
    private static HashSet<int> UnusedLeaseCounters(Gstr1ExpiredLeaseFact[] leases, HashSet<int> issuedCounters)
    {
        var unused = new HashSet<int>();
        foreach (var lease in leases)
        {
            for (var counter = lease.RangeStart + Math.Max(0, lease.UsedCount); counter <= lease.RangeEnd; counter++)
            {
                if (!issuedCounters.Contains(counter))
                {
                    unused.Add(counter);
                }
            }
        }

        return unused;
    }

    private static ParsedNumber? TryParseNumber(string docNumber)
    {
        var slashIndex = docNumber.LastIndexOf('/');
        if (slashIndex < 0 || slashIndex == docNumber.Length - 1)
        {
            return null;
        }

        var suffix = docNumber[(slashIndex + 1)..];
        if (!int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var counter) || counter <= 0)
        {
            return null;
        }

        return new ParsedNumber(docNumber[..(slashIndex + 1)], suffix.Length, counter);
    }

    private static string FormatNumber(string prefix, int counter, int padding) =>
        string.Create(CultureInfo.InvariantCulture, $"{prefix}{counter.ToString($"D{padding}", CultureInfo.InvariantCulture)}");

    private static int DocNumOf(GstDocumentKind kind) =>
        kind == GstDocumentKind.CreditNote ? CreditNoteDocNum : OutwardInvoiceDocNum;

    private static string DocTypeOf(GstDocumentKind kind) =>
        kind == GstDocumentKind.CreditNote ? CreditNoteDocType : OutwardInvoiceDocType;

    private readonly record struct SeriesKey(GstDocumentKind DocKind, string Series, int FiscalYearStart);

    private sealed record ParsedNumber(string Prefix, int Padding, int Counter);
}
