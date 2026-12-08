using Intelibill.Application.Features.GstReturns.Gstr2b.DTOs;
using Intelibill.Application.Features.GstReturns.Gstr2b.Queries;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal static class Gstr2bWorkbookSaxWriter
{
    private static readonly string[] SummaryHeaders = ["Measure", "GSTR-2B", "Books"];

    private static readonly string[] MatchesHeaders =
    [
        "Outcome",
        "Portal GSTIN",
        "Portal document",
        "Portal date",
        "Books GSTIN",
        "Books document",
        "Books date",
        "Differences",
        "Taxable difference",
        "IGST difference",
        "CGST difference",
        "SGST/UTGST difference",
        "Cess difference",
        "Value difference",
        "Confirmed",
    ];

    private static readonly string[] CasesHeaders =
    [
        "Case",
        "Match key",
        "Supplier GSTIN",
        "Outcome",
        "Status",
        "Resolution",
        "Reason",
        "Deferred to",
        "Supplier flagged",
    ];

    private static readonly string[] ArchiveHeaders =
    [
        "Section",
        "Kind",
        "Supplier GSTIN",
        "Document",
        "Document date",
        "ITC availability",
        "Taxable",
        "IGST",
        "CGST",
        "SGST/UTGST",
        "Cess",
        "Document value",
    ];

    private static readonly string[] AdviceHeaders =
    [
        "Supplier GSTIN",
        "Portal document",
        "Document date",
        "Outcome",
        "Suggested review action",
        "Reason",
        "Books document",
    ];

    public static void Write(
        Gstr2bReport report,
        Gstr2bExportKind kind,
        Stream destination,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(destination);
        ct.ThrowIfCancellationRequested();

        using var workbook = new SaxWorkbookWriter(destination);
        if (kind == Gstr2bExportKind.Reconciliation)
        {
            WriteSummary(workbook, report.Summary);
            WriteMatches(workbook, report.Matches, ct);
            WriteCases(workbook, report.Cases, ct);
            WriteArchive(workbook, report.ArchivedDocuments, ct);
        }

        WriteAdvice(workbook, report, ct);
    }

    private static void WriteSummary(SaxWorkbookWriter workbook, Gstr2bSummaryDto summary)
    {
        workbook.WriteSheet("Summary", 1, [27, 22, 22], sheet =>
        {
            WriteHeaders(sheet, SummaryHeaders);
            var row = 2;
            WriteTextRow(sheet, row++, "Period", summary.Period);
            WriteTextRow(sheet, row++, "Recipient GSTIN", summary.RecipientGstin);
            WriteOptionalIntRow(sheet, row++, "Import version", summary.CurrentImport?.Version);
            WriteBoolRow(sheet, row++, "Filed GSTR-3B", summary.Filed);
            WriteTotalsRow(sheet, row++, "Taxable", summary.PortalTotals.Taxable, summary.BookTotals.Taxable);
            WriteTotalsRow(sheet, row++, "IGST", summary.PortalTotals.Igst, summary.BookTotals.Igst);
            WriteTotalsRow(sheet, row++, "CGST", summary.PortalTotals.Cgst, summary.BookTotals.Cgst);
            WriteTotalsRow(sheet, row++, "SGST/UTGST", summary.PortalTotals.Sgst, summary.BookTotals.Sgst);
            WriteTotalsRow(sheet, row++, "Cess", summary.PortalTotals.Cess, summary.BookTotals.Cess);
            WriteTotalsRow(sheet, row++, "Document value", summary.PortalTotals.DocumentValue, summary.BookTotals.DocumentValue);
            WriteIntRow(sheet, row++, "Open cases", summary.OpenCaseCount);

            foreach (var entry in summary.Counts)
            {
                WriteIntRow(sheet, row++, entry.Key.ToString(), entry.Value);
            }
        });
    }

    private static void WriteMatches(
        SaxWorkbookWriter workbook,
        IReadOnlyCollection<Gstr2bMatchDto> matches,
        CancellationToken ct)
    {
        workbook.WriteSheet("Matches", 1, SaxWorkbookWriter.UniformWidths(MatchesHeaders.Length, 22), sheet =>
        {
            WriteHeaders(sheet, MatchesHeaders);
            var row = 2;
            foreach (var match in matches)
            {
                ct.ThrowIfCancellationRequested();
                sheet.BeginRow(row++);
                sheet.WriteText(1, match.Outcome.ToString(), SaxStyle.Default);
                WriteOptionalText(sheet, 2, match.Portal?.SupplierGstin);
                WriteOptionalText(sheet, 3, match.Portal?.DocumentNumber);
                WriteOptionalDate(sheet, 4, match.Portal?.DocumentDate);
                WriteOptionalText(sheet, 5, match.Books?.SupplierGstin);
                WriteOptionalText(sheet, 6, match.Books?.DocumentNumber);
                WriteOptionalDate(sheet, 7, match.Books?.DocumentDate);
                sheet.WriteText(8, match.Differences.ToString(), SaxStyle.Default);
                sheet.WriteNumber(9, match.Deltas.Taxable, SaxStyle.Amount);
                sheet.WriteNumber(10, match.Deltas.Igst, SaxStyle.Amount);
                sheet.WriteNumber(11, match.Deltas.Cgst, SaxStyle.Amount);
                sheet.WriteNumber(12, match.Deltas.Sgst, SaxStyle.Amount);
                sheet.WriteNumber(13, match.Deltas.Cess, SaxStyle.Amount);
                sheet.WriteNumber(14, match.Deltas.DocumentValue, SaxStyle.Amount);
                sheet.WriteBool(15, match.IsUserConfirmed, SaxStyle.Default);
                sheet.EndRow();
            }
        });
    }

    private static void WriteCases(
        SaxWorkbookWriter workbook,
        IReadOnlyCollection<Gstr2bCaseDto> cases,
        CancellationToken ct)
    {
        double[] widths = [22, 34, 22, 22, 22, 22, 45, 22, 22];
        workbook.WriteSheet("Cases", 1, widths, sheet =>
        {
            WriteHeaders(sheet, CasesHeaders);
            var row = 2;
            foreach (var item in cases)
            {
                ct.ThrowIfCancellationRequested();
                sheet.BeginRow(row++);
                sheet.WriteText(1, item.Id.ToString(), SaxStyle.Default);
                sheet.WriteText(2, item.MatchKey, SaxStyle.Default);
                sheet.WriteText(3, item.SupplierGstin, SaxStyle.Default);
                sheet.WriteText(4, item.Outcome.ToString(), SaxStyle.Default);
                sheet.WriteText(5, item.Status.ToString(), SaxStyle.Default);
                WriteOptionalText(sheet, 6, item.Resolution?.ToString());
                WriteOptionalText(sheet, 7, item.Reason);
                WriteOptionalText(sheet, 8, item.DeferredToPeriod);
                sheet.WriteBool(9, item.SupplierFlagged, SaxStyle.Default);
                sheet.EndRow();
            }
        });
    }

    private static void WriteArchive(
        SaxWorkbookWriter workbook,
        IReadOnlyCollection<Gstr2bDocumentDto> archived,
        CancellationToken ct)
    {
        workbook.WriteSheet("Other portal documents", 1, SaxWorkbookWriter.UniformWidths(ArchiveHeaders.Length, 22), sheet =>
        {
            WriteHeaders(sheet, ArchiveHeaders);
            var row = 2;
            foreach (var line in archived)
            {
                ct.ThrowIfCancellationRequested();
                sheet.BeginRow(row++);
                WriteOptionalText(sheet, 1, line.Section?.ToString());
                sheet.WriteText(2, line.Kind.ToString(), SaxStyle.Default);
                sheet.WriteText(3, line.SupplierGstin, SaxStyle.Default);
                sheet.WriteText(4, line.DocumentNumber, SaxStyle.Default);
                sheet.WriteDate(5, line.DocumentDate.ToDateTime(TimeOnly.MinValue), SaxStyle.Date);
                WriteOptionalText(sheet, 6, line.ItcAvailability?.ToString());
                sheet.WriteNumber(7, line.Amounts.Taxable, SaxStyle.Amount);
                sheet.WriteNumber(8, line.Amounts.Igst, SaxStyle.Amount);
                sheet.WriteNumber(9, line.Amounts.Cgst, SaxStyle.Amount);
                sheet.WriteNumber(10, line.Amounts.Sgst, SaxStyle.Amount);
                sheet.WriteNumber(11, line.Amounts.Cess, SaxStyle.Amount);
                sheet.WriteNumber(12, line.Amounts.DocumentValue, SaxStyle.Amount);
                sheet.EndRow();
            }
        });
    }

    private static void WriteAdvice(SaxWorkbookWriter workbook, Gstr2bReport report, CancellationToken ct)
    {
        double[] widths = [22, 22, 22, 22, 22, 55, 22];
        workbook.WriteSheet("IMS advice", 1, widths, sheet =>
        {
            WriteHeaders(sheet, AdviceHeaders);
            var row = 2;
            foreach (var match in report.Matches)
            {
                ct.ThrowIfCancellationRequested();
                sheet.BeginRow(row++);
                WriteOptionalText(sheet, 1, match.Portal?.SupplierGstin ?? match.Books?.SupplierGstin);
                WriteOptionalText(sheet, 2, match.Portal?.DocumentNumber);
                WriteOptionalDate(sheet, 3, match.Portal?.DocumentDate);
                sheet.WriteText(4, match.Outcome.ToString(), SaxStyle.Default);
                sheet.WriteText(5, match.ImsAdvice.ToString(), SaxStyle.Default);
                sheet.WriteText(6, Gstr2bWorkbookRenderer.DescribeAdvice(match.AdviceReason), SaxStyle.Default);
                WriteOptionalText(sheet, 7, match.Books?.DocumentNumber);
                sheet.EndRow();
            }

            sheet.BeginRow(report.Matches.Length + 3);
            sheet.WriteText(
                1,
                "Review these suggestions against purchase evidence and actions available on the GST portal.",
                SaxStyle.Italic);
            sheet.EndRow();
        });
    }

    private static void WriteHeaders(SaxSheetWriter sheet, string[] headers)
    {
        sheet.BeginRow(1);
        for (var i = 0; i < headers.Length; i++)
        {
            sheet.WriteText(i + 1, headers[i], SaxStyle.Bold);
        }

        sheet.EndRow();
    }

    private static void WriteTextRow(SaxSheetWriter sheet, int row, string label, string value)
    {
        sheet.BeginRow(row);
        sheet.WriteText(1, label, SaxStyle.Default);
        sheet.WriteText(2, value, SaxStyle.Default);
        sheet.EndRow();
    }

    private static void WriteBoolRow(SaxSheetWriter sheet, int row, string label, bool value)
    {
        sheet.BeginRow(row);
        sheet.WriteText(1, label, SaxStyle.Default);
        sheet.WriteBool(2, value, SaxStyle.Default);
        sheet.EndRow();
    }

    private static void WriteIntRow(SaxSheetWriter sheet, int row, string label, int value)
    {
        sheet.BeginRow(row);
        sheet.WriteText(1, label, SaxStyle.Default);
        sheet.WriteInt(2, value, SaxStyle.Integer);
        sheet.EndRow();
    }

    private static void WriteOptionalIntRow(SaxSheetWriter sheet, int row, string label, int? value)
    {
        sheet.BeginRow(row);
        sheet.WriteText(1, label, SaxStyle.Default);
        if (value.HasValue)
        {
            sheet.WriteInt(2, value.Value, SaxStyle.Integer);
        }

        sheet.EndRow();
    }

    private static void WriteTotalsRow(SaxSheetWriter sheet, int row, string label, decimal portal, decimal books)
    {
        sheet.BeginRow(row);
        sheet.WriteText(1, label, SaxStyle.Default);
        sheet.WriteNumber(2, portal, SaxStyle.Amount);
        sheet.WriteNumber(3, books, SaxStyle.Amount);
        sheet.EndRow();
    }

    private static void WriteOptionalText(SaxSheetWriter sheet, int column, string? value)
    {
        if (value is not null)
        {
            sheet.WriteText(column, value, SaxStyle.Default);
        }
    }

    private static void WriteOptionalDate(SaxSheetWriter sheet, int column, DateOnly? date)
    {
        if (date.HasValue)
        {
            sheet.WriteDate(column, date.Value.ToDateTime(TimeOnly.MinValue), SaxStyle.Date);
        }
    }
}
