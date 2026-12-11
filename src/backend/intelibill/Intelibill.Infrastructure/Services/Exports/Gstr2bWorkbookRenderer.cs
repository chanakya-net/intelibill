using ClosedXML.Excel;
using Intelibill.Application.Features.GstReturns.Gstr2b.DTOs;
using Intelibill.Application.Features.GstReturns.Gstr2b.Queries;
using Intelibill.Infrastructure.Services.Exports.Streaming;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed class Gstr2bWorkbookRenderer : IGstr2bWorkbookRenderer
{
    private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

#pragma warning disable CA1062 // An explicit null guard on report would change exception behavior.
    public Gstr2bExportDto Render(Gstr2bReport report, Gstr2bExportKind kind, CancellationToken ct)
    {
        using var workbook = new XLWorkbook();
        if (kind == Gstr2bExportKind.Reconciliation)
        {
            WriteSummary(workbook, report.Summary);
            WriteMatches(workbook, report.Matches, ct);
            WriteCases(workbook, report.Cases, ct);
            WriteArchive(workbook, report.ArchivedDocuments, ct);
        }

        WriteAdvice(workbook, report, ct);
        var suffix = kind == Gstr2bExportKind.Reconciliation ? "reconciliation" : "ims-advice";
        using var stream = new MemoryStream();
        ct.ThrowIfCancellationRequested();
        workbook.SaveAs(stream);
        return new Gstr2bExportDto(stream.ToArray(), ExcelContentType, $"gstr2b-{report.Summary.Period}-{suffix}.xlsx");
    }
#pragma warning restore CA1062

    public Task WriteToStreamAsync(Gstr2bReport report, Gstr2bExportKind kind, Stream destination, CancellationToken ct)
    {
        Gstr2bWorkbookSaxWriter.Write(report, kind, destination, ct);
        return Task.CompletedTask;
    }

    private static void WriteSummary(XLWorkbook workbook, Gstr2bSummaryDto summary)
    {
        var sheet = AddSheet(workbook, "Summary", ["Measure", "GSTR-2B", "Books"]);
        object?[][] rows =
        [
            ["Period", summary.Period],
            ["Recipient GSTIN", summary.RecipientGstin],
            ["Import version", summary.CurrentImport?.Version],
            ["Filed GSTR-3B", summary.Filed],
            ["Taxable", summary.PortalTotals.Taxable, summary.BookTotals.Taxable],
            ["IGST", summary.PortalTotals.Igst, summary.BookTotals.Igst],
            ["CGST", summary.PortalTotals.Cgst, summary.BookTotals.Cgst],
            ["SGST/UTGST", summary.PortalTotals.Sgst, summary.BookTotals.Sgst],
            ["Cess", summary.PortalTotals.Cess, summary.BookTotals.Cess],
            ["Document value", summary.PortalTotals.DocumentValue, summary.BookTotals.DocumentValue],
            ["Open cases", summary.OpenCaseCount],
        ];
        sheet.Cell(2, 1).InsertData(rows.Concat(summary.Counts.Select(entry => new object?[] { entry.Key.ToString(), entry.Value })));
        sheet.Column(1).Width = 27;
    }

    private static void WriteMatches(XLWorkbook workbook, IReadOnlyCollection<Gstr2bMatchDto> matches, CancellationToken ct)
    {
        var sheet = AddSheet(workbook, "Matches",
            ["Outcome", "Portal GSTIN", "Portal document", "Portal date", "Books GSTIN", "Books document", "Books date", "Differences",
                "Taxable difference", "IGST difference", "CGST difference", "SGST/UTGST difference", "Cess difference", "Value difference",
                "Confirmed"]);
        var rows = matches.Select(match => new object?[]
        {
            match.Outcome.ToString(), match.Portal?.SupplierGstin, match.Portal?.DocumentNumber,
            match.Portal?.DocumentDate.ToDateTime(TimeOnly.MinValue),
            match.Books?.SupplierGstin, match.Books?.DocumentNumber, match.Books?.DocumentDate.ToDateTime(TimeOnly.MinValue),
            match.Differences.ToString(), match.Deltas.Taxable, match.Deltas.Igst, match.Deltas.Cgst,
            match.Deltas.Sgst, match.Deltas.Cess, match.Deltas.DocumentValue, match.IsUserConfirmed,
        });
        InsertRows(sheet, rows, ct);
        sheet.Columns(9, 14).Style.NumberFormat.Format = "#,##0.00";
    }

    private static void WriteCases(XLWorkbook workbook, IReadOnlyCollection<Gstr2bCaseDto> cases, CancellationToken ct)
    {
        var sheet = AddSheet(workbook, "Cases",
            ["Case", "Match key", "Supplier GSTIN", "Outcome", "Status", "Resolution", "Reason", "Deferred to", "Supplier flagged"]);
        var rows = cases.Select(item => new object?[]
        {
            item.Id.ToString(), item.MatchKey, item.SupplierGstin, item.Outcome.ToString(), item.Status.ToString(),
            item.Resolution?.ToString(), item.Reason, item.DeferredToPeriod, item.SupplierFlagged,
        });
        InsertRows(sheet, rows, ct);
        sheet.Column(2).Width = 34;
        sheet.Column(7).Width = 45;
    }

    private static void WriteArchive(XLWorkbook workbook, IReadOnlyCollection<Gstr2bDocumentDto> archived, CancellationToken ct)
    {
        var sheet = AddSheet(workbook, "Other portal documents",
            ["Section", "Kind", "Supplier GSTIN", "Document", "Document date", "ITC availability", "Taxable", "IGST", "CGST",
                "SGST/UTGST", "Cess", "Document value"]);
        var rows = archived.Select(line => new object?[]
        {
            line.Section?.ToString(), line.Kind.ToString(), line.SupplierGstin, line.DocumentNumber,
            line.DocumentDate.ToDateTime(TimeOnly.MinValue), line.ItcAvailability?.ToString(), line.Amounts.Taxable, line.Amounts.Igst,
            line.Amounts.Cgst, line.Amounts.Sgst, line.Amounts.Cess, line.Amounts.DocumentValue,
        });
        InsertRows(sheet, rows, ct);
    }

    private static void WriteAdvice(XLWorkbook workbook, Gstr2bReport report, CancellationToken ct)
    {
        var sheet = AddSheet(workbook, "IMS advice",
            ["Supplier GSTIN", "Portal document", "Document date", "Outcome", "Suggested review action", "Reason", "Books document"]);
        var rows = report.Matches.Select(match => new object?[]
        {
            match.Portal?.SupplierGstin ?? match.Books?.SupplierGstin,
            match.Portal?.DocumentNumber,
            match.Portal?.DocumentDate.ToDateTime(TimeOnly.MinValue),
            match.Outcome.ToString(),
            match.ImsAdvice.ToString(),
            DescribeAdvice(match.AdviceReason),
            match.Books?.DocumentNumber,
        });
        InsertRows(sheet, rows, ct);
        sheet.Column(6).Width = 55;
        var note = sheet.Cell(report.Matches.Length + 3, 1);
        note.Value = "Review these suggestions against purchase evidence and actions available on the GST portal.";
        note.Style.Font.Italic = true;
    }

    internal static string DescribeAdvice(string reason) => reason switch
    {
        "NoPortalDocument" => "Follow up with the supplier. No matching portal document was found.",
        "ReviewPortalAvailability" => "Review the ITC availability shown by the portal.",
        "ReverseChargeOutsideIms" => "Reverse-charge records are reviewed outside IMS.",
        "VerifySupplierGstin" => "Check the supplier GSTIN against the invoice.",
        "ReviewSection175" => "Review the section 17(5) treatment with your accountant.",
        "PairConfirmed" => "A reviewer confirmed the document pair.",
        "Matched" => "The documents matched within the configured tolerances.",
        "Deferred" => "A reviewer deferred the case to a later period.",
        "NotOurInvoice" => "A reviewer marked this as another recipient's invoice.",
        "DuplicateClaim" => "A reviewer identified a duplicate claim.",
        "GoodsNotReceived" => "A reviewer marked the goods as unreceived.",
        _ => "Review the purchase evidence and the differences.",
    };

    private static IXLWorksheet AddSheet(XLWorkbook workbook, string name, string[] headers)
    {
        var sheet = workbook.Worksheets.Add(name);
        for (var column = 0; column < headers.Length; column++)
        {
            sheet.Cell(1, column + 1).Value = headers[column];
        }

        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        sheet.Columns(1, headers.Length).Width = 22;
        return sheet;
    }

    private static void InsertRows(IXLWorksheet sheet, IEnumerable<object?[]> rows, CancellationToken ct) =>
        sheet.Cell(2, 1).InsertData(rows.Select(row =>
        {
            ct.ThrowIfCancellationRequested();
            return row;
        }));
}
