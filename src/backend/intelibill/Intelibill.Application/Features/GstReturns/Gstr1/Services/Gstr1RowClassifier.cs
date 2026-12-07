using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr1.Services;

public sealed record ClassifiedGstr1Line(
    int LineNumber,
    GstSupplyClass SupplyClass,
    bool NeedsClassReview,
    string? HsnSac,
    string Uqc,
    decimal Quantity,
    decimal RatePercent,
    decimal TaxableValue,
    decimal Igst,
    decimal Cgst,
    decimal SgstUtgst,
    decimal Cess);

public sealed record ClassifiedGstr1Document(
    GstDocumentKind DocKind,
    InvoiceDocumentType DocType,
    string SellerGstin,
    string DocSeries,
    string DocNumber,
    DateOnly DocDate,
    int ReturnPeriod,
    int FiscalYearStart,
    string? OriginalDocNumber,
    DateOnly? OriginalDocDate,
    string? BuyerGstin,
    string? RecipientName,
    string PlaceOfSupply,
    bool IsInterstate,
    bool ReverseCharge,
    decimal DocumentValue,
    bool IsCancelled,
    bool IsRegisteredBuyer,
    bool AlreadyReportedInIff,
    bool IsB2cl,
    DateOnly? CarriedForwardFrom,
    IReadOnlyList<ClassifiedGstr1Line> Lines);

/// <summary>
/// Nets original and cancellation ledger rows per document, resolves B2B/B2CL/B2CS/CDNR/CDNUR routing,
/// flags carried-forward documents, and marks registered documents already filed via QRMP IFF.
/// </summary>
public static class Gstr1RowClassifier
{
    public static IReadOnlyList<ClassifiedGstr1Document> Classify(Gstr1SourceInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var invoiceLookup = BuildInvoiceLookup(input);
        var grouped = input.Rows
            .GroupBy(row => (row.DocKind, row.FiscalYearStart, row.DocNumber))
            .OrderBy(group => group.Key.DocKind)
            .ThenBy(group => group.Key.FiscalYearStart)
            .ThenBy(group => group.Key.DocNumber, StringComparer.Ordinal);

        var documents = new List<ClassifiedGstr1Document>();
        foreach (var group in grouped)
        {
            documents.Add(ClassifyDocument(group.ToArray(), input, invoiceLookup));
        }

        return documents;
    }

    private static Dictionary<(int FiscalYearStart, string DocNumber), Gstr1OriginalInvoiceInfo> BuildInvoiceLookup(
        Gstr1SourceInput input)
    {
        var map = new Dictionary<(int, string), Gstr1OriginalInvoiceInfo>();
        foreach (var row in input.Rows)
        {
            if (row.DocKind != GstDocumentKind.Invoice || row.EntryKind != GstLedgerEntryKind.Original)
            {
                continue;
            }

            var key = (row.FiscalYearStart, row.DocNumber);
            map.TryAdd(key, new Gstr1OriginalInvoiceInfo(
                Math.Abs(row.InvoiceValue),
                row.DocDate,
                row.IsInterstate));
        }

        return map;
    }

    private static ClassifiedGstr1Document ClassifyDocument(
        Gstr1OutwardRow[] rows,
        Gstr1SourceInput input,
        Dictionary<(int FiscalYearStart, string DocNumber), Gstr1OriginalInvoiceInfo> periodInvoices)
    {
        var header = rows.FirstOrDefault(r => r.EntryKind == GstLedgerEntryKind.Original) ?? rows[0];
        var hasCancellation = rows.Any(r => r.EntryKind == GstLedgerEntryKind.Cancellation);
        var netLines = NetDocumentLines(rows);
        var isCancelled = hasCancellation && netLines.All(IsZeroLine);

        var buyerGstin = Gstin.Normalize(header.BuyerGstin);
        var isRegistered = buyerGstin is not null;
        var alreadyReportedInIff = input.Key.ReturnType == GstReturnType.Gstr1
            && input.Key.PeriodKind == GstPeriodKind.Quarter
            && isRegistered
            && input.ChecklistFacts.FiledIffMonths.Contains(header.ReturnPeriod);

        var documentValue = Math.Abs(header.InvoiceValue);
        var isB2cl = ResolveIsB2cl(header, documentValue, isRegistered, input, periodInvoices);
        var carriedForwardFrom = header.DocDate < input.Key.PeriodStart
            ? new DateOnly(header.DocDate.Year, header.DocDate.Month, 1)
            : (DateOnly?)null;
        var recipientName = ResolveRecipientName(header, input.ChecklistFacts);

        return new ClassifiedGstr1Document(
            header.DocKind,
            header.DocType,
            header.Gstin,
            header.DocSeries,
            header.DocNumber,
            header.DocDate,
            header.ReturnPeriod,
            header.FiscalYearStart,
            header.OriginalDocNumber,
            header.OriginalDocDate,
            buyerGstin,
            recipientName,
            header.PlaceOfSupply,
            header.IsInterstate,
            header.ReverseCharge,
            documentValue,
            isCancelled,
            isRegistered,
            alreadyReportedInIff,
            isB2cl,
            carriedForwardFrom,
            isCancelled ? [] : netLines);
    }

    private static ClassifiedGstr1Line[] NetDocumentLines(Gstr1OutwardRow[] rows)
    {
        return rows
            .GroupBy(r => r.LineNumber)
            .OrderBy(g => g.Key)
            .Select(group =>
            {
                var first = group.FirstOrDefault(r => r.EntryKind == GstLedgerEntryKind.Original) ?? group.First();
                return new ClassifiedGstr1Line(
                    group.Key,
                    first.SupplyClass,
                    first.NeedsClassReview,
                    HsnCode.Normalize(first.HsnSac),
                    first.Uqc,
                    group.Sum(r => r.Quantity),
                    first.RatePercent,
                    group.Sum(r => r.TaxableValue),
                    group.Sum(r => r.Igst),
                    group.Sum(r => r.Cgst),
                    group.Sum(r => r.SgstUtgst),
                    group.Sum(r => r.Cess));
            })
            .ToArray();
    }

    private static bool IsZeroLine(ClassifiedGstr1Line line) =>
        line.TaxableValue == 0m
        && line.Igst == 0m
        && line.Cgst == 0m
        && line.SgstUtgst == 0m
        && line.Cess == 0m
        && line.Quantity == 0m;

    private static bool ResolveIsB2cl(
        Gstr1OutwardRow header,
        decimal documentValue,
        bool isRegistered,
        Gstr1SourceInput input,
        Dictionary<(int FiscalYearStart, string DocNumber), Gstr1OriginalInvoiceInfo> periodInvoices)
    {
        if (isRegistered || !header.IsInterstate)
        {
            return false;
        }

        if (header.DocKind == GstDocumentKind.Invoice)
        {
            return B2clThreshold.IsLarge(header.DocDate, documentValue);
        }

        if (header.DocKind != GstDocumentKind.CreditNote)
        {
            return false;
        }

        if (header.OriginalDocNumber is not null)
        {
            if (input.ChecklistFacts.OriginalInvoicesByNumber.TryGetValue(header.OriginalDocNumber, out var externalOrig))
            {
                return externalOrig.IsInterstate && B2clThreshold.IsLarge(externalOrig.InvoiceDate, externalOrig.InvoiceValue);
            }

            if (header.OriginalDocDate is { } origDate)
            {
                var origFy = Domain.ValueObjects.FiscalYear.ForBusinessDate(origDate).StartYear;
                if (periodInvoices.TryGetValue((origFy, header.OriginalDocNumber), out var samePeriodOrig))
                {
                    return samePeriodOrig.IsInterstate
                        && B2clThreshold.IsLarge(samePeriodOrig.InvoiceDate, samePeriodOrig.InvoiceValue);
                }
            }
        }

        return B2clThreshold.IsLarge(header.OriginalDocDate ?? header.DocDate, documentValue);
    }

    private static string? ResolveRecipientName(Gstr1OutwardRow header, Gstr1ChecklistFacts facts)
    {
        if (header.SaleId is { } saleId && facts.CustomerNamesBySaleId.TryGetValue(saleId, out var saleName))
        {
            return saleName;
        }

        if (header.SaleReturnId is { } returnId
            && facts.CustomerNamesByReturnId.TryGetValue(returnId, out var returnName))
        {
            return returnName;
        }

        return null;
    }
}
