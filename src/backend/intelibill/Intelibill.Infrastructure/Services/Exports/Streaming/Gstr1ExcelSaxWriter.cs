using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Domain.Common;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal static class Gstr1ExcelSaxWriter
{
    private static readonly string[] B2bHeaders =
    [
        "GSTIN/UIN of Recipient",
        "Receiver Name",
        "Invoice Number",
        "Invoice date",
        "Invoice Value",
        "Place Of Supply",
        "Reverse Charge",
        "Applicable % of Tax Rate",
        "Invoice Type",
        "E-Commerce GSTIN",
        "Rate",
        "Taxable Value",
        "Cess Amount",
    ];

    private static readonly string[] B2clHeaders =
    [
        "Invoice Number",
        "Invoice date",
        "Invoice Value",
        "Place Of Supply",
        "Applicable % of Tax Rate",
        "Rate",
        "Taxable Value",
        "Cess Amount",
        "E-Commerce GSTIN",
    ];

    private static readonly string[] B2csHeaders =
    [
        "Type",
        "Place Of Supply",
        "Applicable % of Tax Rate",
        "Rate",
        "Taxable Value",
        "Cess Amount",
        "E-Commerce GSTIN",
    ];

    private static readonly string[] CdnrHeaders =
    [
        "GSTIN/UIN of Recipient",
        "Receiver Name",
        "Note Number",
        "Note Date",
        "Note Type",
        "Place Of Supply",
        "Reverse Charge",
        "Note Supply Type",
        "Note Value",
        "Applicable % of Tax Rate",
        "Rate",
        "Taxable Value",
        "Cess Amount",
    ];

    private static readonly string[] CdnurHeaders =
    [
        "UR Type",
        "Note Number",
        "Note Date",
        "Note Type",
        "Place Of Supply",
        "Note Value",
        "Applicable % of Tax Rate",
        "Rate",
        "Taxable Value",
        "Cess Amount",
    ];

    private static readonly string[] ExempHeaders =
    [
        "Description",
        "Nil Rated Supplies",
        "Exempted (other than nil rated/non GST supply)",
        "Non-GST Supplies",
    ];

    private static readonly string[] HsnHeaders =
    [
        "HSN",
        "Description",
        "UQC",
        "Total Quantity",
        "Total Value",
        "Rate",
        "Taxable Value",
        "Integrated Tax Amount",
        "Central Tax Amount",
        "State/UT Tax Amount",
        "Cess Amount",
    ];

    private static readonly string[] DocsHeaders =
    [
        "Nature of Document",
        "Sr. No. From",
        "Sr. No. To",
        "Total Number",
        "Cancelled",
    ];

    public static void Write(Gstr1Report report, Stream destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(destination);
        cancellationToken.ThrowIfCancellationRequested();

        using var workbook = new SaxWorkbookWriter(destination);
        WriteB2b(workbook, report.B2b, cancellationToken);
        WriteB2cl(workbook, report.B2cl, cancellationToken);
        WriteB2cs(workbook, report.B2cs, cancellationToken);
        WriteCdnr(workbook, report.Cdnr, cancellationToken);
        WriteCdnur(workbook, report.Cdnur, cancellationToken);
        WriteExemp(workbook, report.Exemp, cancellationToken);
        WriteHsn(workbook, "hsn(b2b)", report.HsnB2b, cancellationToken);
        WriteHsn(workbook, "hsn(b2c)", report.HsnB2c, cancellationToken);
        WriteDocs(workbook, report.Docs, cancellationToken);
    }

    private static void WriteB2b(SaxWorkbookWriter workbook, IReadOnlyList<Gstr1B2bInvoice> invoices, CancellationToken ct)
    {
        workbook.WriteSheet("b2b,sez,de", 0, SaxWorkbookWriter.UniformWidths(B2bHeaders.Length, 18), sheet =>
        {
            WriteHeaders(sheet, B2bHeaders);
            var row = 2;
            foreach (var inv in invoices)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var item in inv.Items)
                {
                    sheet.BeginRow(row++);
                    sheet.WriteText(1, inv.RecipientGstin, SaxStyle.Text);
                    sheet.WriteText(2, inv.RecipientName ?? string.Empty, SaxStyle.Text);
                    sheet.WriteText(3, inv.InvoiceNumber, SaxStyle.Text);
                    WriteDate(sheet, 4, inv.InvoiceDate);
                    sheet.WriteNumber(5, inv.InvoiceValue, SaxStyle.Amount);
                    WritePos(sheet, 6, inv.PlaceOfSupply);
                    sheet.WriteText(7, inv.ReverseCharge ? "Y" : "N", SaxStyle.Text);
                    sheet.WriteText(8, string.Empty, SaxStyle.Text);
                    sheet.WriteText(9, "Regular B2B", SaxStyle.Text);
                    sheet.WriteText(10, string.Empty, SaxStyle.Text);
                    sheet.WriteNumber(11, item.RatePercent, SaxStyle.DecimalShort);
                    sheet.WriteNumber(12, item.TaxableValue, SaxStyle.Amount);
                    sheet.WriteNumber(13, item.Cess, SaxStyle.Amount);
                    sheet.EndRow();
                }
            }
        });
    }

    private static void WriteB2cl(SaxWorkbookWriter workbook, IReadOnlyList<Gstr1B2clInvoice> invoices, CancellationToken ct)
    {
        workbook.WriteSheet("b2cl", 0, SaxWorkbookWriter.UniformWidths(B2clHeaders.Length, 18), sheet =>
        {
            WriteHeaders(sheet, B2clHeaders);
            var row = 2;
            foreach (var inv in invoices)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var item in inv.Items)
                {
                    sheet.BeginRow(row++);
                    sheet.WriteText(1, inv.InvoiceNumber, SaxStyle.Text);
                    WriteDate(sheet, 2, inv.InvoiceDate);
                    sheet.WriteNumber(3, inv.InvoiceValue, SaxStyle.Amount);
                    WritePos(sheet, 4, inv.PlaceOfSupply);
                    sheet.WriteText(5, string.Empty, SaxStyle.Text);
                    sheet.WriteNumber(6, item.RatePercent, SaxStyle.DecimalShort);
                    sheet.WriteNumber(7, item.TaxableValue, SaxStyle.Amount);
                    sheet.WriteNumber(8, item.Cess, SaxStyle.Amount);
                    sheet.WriteText(9, string.Empty, SaxStyle.Text);
                    sheet.EndRow();
                }
            }
        });
    }

    private static void WriteB2cs(SaxWorkbookWriter workbook, IReadOnlyList<Gstr1B2csRow> rows, CancellationToken ct)
    {
        workbook.WriteSheet("b2cs", 0, SaxWorkbookWriter.UniformWidths(B2csHeaders.Length, 18), sheet =>
        {
            WriteHeaders(sheet, B2csHeaders);
            var rowIndex = 2;
            foreach (var item in rows)
            {
                ct.ThrowIfCancellationRequested();
                sheet.BeginRow(rowIndex++);
                sheet.WriteText(1, item.Type, SaxStyle.Text);
                WritePos(sheet, 2, item.PlaceOfSupply);
                sheet.WriteText(3, string.Empty, SaxStyle.Text);
                sheet.WriteNumber(4, item.RatePercent, SaxStyle.DecimalShort);
                sheet.WriteNumber(5, item.TaxableValue, SaxStyle.Amount);
                sheet.WriteNumber(6, item.Cess, SaxStyle.Amount);
                sheet.WriteText(7, string.Empty, SaxStyle.Text);
                sheet.EndRow();
            }
        });
    }

    private static void WriteCdnr(SaxWorkbookWriter workbook, IReadOnlyList<Gstr1CreditNote> notes, CancellationToken ct)
    {
        workbook.WriteSheet("cdnr", 0, SaxWorkbookWriter.UniformWidths(CdnrHeaders.Length, 18), sheet =>
        {
            WriteHeaders(sheet, CdnrHeaders);
            var row = 2;
            foreach (var note in notes)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var item in note.Items)
                {
                    sheet.BeginRow(row++);
                    sheet.WriteText(1, note.RecipientGstin ?? string.Empty, SaxStyle.Text);
                    sheet.WriteText(2, note.RecipientName ?? string.Empty, SaxStyle.Text);
                    sheet.WriteText(3, note.NoteNumber, SaxStyle.Text);
                    WriteDate(sheet, 4, note.NoteDate);
                    sheet.WriteText(5, "C", SaxStyle.Text);
                    WritePos(sheet, 6, note.PlaceOfSupply);
                    sheet.WriteText(7, note.ReverseCharge ? "Y" : "N", SaxStyle.Text);
                    sheet.WriteText(8, "Regular B2B", SaxStyle.Text);
                    sheet.WriteNumber(9, note.NoteValue, SaxStyle.Amount);
                    sheet.WriteText(10, string.Empty, SaxStyle.Text);
                    sheet.WriteNumber(11, item.RatePercent, SaxStyle.DecimalShort);
                    sheet.WriteNumber(12, item.TaxableValue, SaxStyle.Amount);
                    sheet.WriteNumber(13, item.Cess, SaxStyle.Amount);
                    sheet.EndRow();
                }
            }
        });
    }

    private static void WriteCdnur(SaxWorkbookWriter workbook, IReadOnlyList<Gstr1CreditNote> notes, CancellationToken ct)
    {
        workbook.WriteSheet("cdnur", 0, SaxWorkbookWriter.UniformWidths(CdnurHeaders.Length, 18), sheet =>
        {
            WriteHeaders(sheet, CdnurHeaders);
            var row = 2;
            foreach (var note in notes)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var item in note.Items)
                {
                    sheet.BeginRow(row++);
                    sheet.WriteText(1, note.SupplyCategory, SaxStyle.Text);
                    sheet.WriteText(2, note.NoteNumber, SaxStyle.Text);
                    WriteDate(sheet, 3, note.NoteDate);
                    sheet.WriteText(4, "C", SaxStyle.Text);
                    WritePos(sheet, 5, note.PlaceOfSupply);
                    sheet.WriteNumber(6, note.NoteValue, SaxStyle.Amount);
                    sheet.WriteText(7, string.Empty, SaxStyle.Text);
                    sheet.WriteNumber(8, item.RatePercent, SaxStyle.DecimalShort);
                    sheet.WriteNumber(9, item.TaxableValue, SaxStyle.Amount);
                    sheet.WriteNumber(10, item.Cess, SaxStyle.Amount);
                    sheet.EndRow();
                }
            }
        });
    }

    private static void WriteExemp(SaxWorkbookWriter workbook, IReadOnlyList<Gstr1NilRow> rows, CancellationToken ct)
    {
        workbook.WriteSheet("exemp", 0, SaxWorkbookWriter.UniformWidths(ExempHeaders.Length, 24), sheet =>
        {
            WriteHeaders(sheet, ExempHeaders);
            var row = 2;
            foreach (var item in rows)
            {
                ct.ThrowIfCancellationRequested();
                sheet.BeginRow(row++);
                sheet.WriteText(1, ExempDescription(item.SupplyType), SaxStyle.Text);
                sheet.WriteNumber(2, item.NilRated, SaxStyle.Amount);
                sheet.WriteNumber(3, item.Exempt, SaxStyle.Amount);
                sheet.WriteNumber(4, item.NonGst, SaxStyle.Amount);
                sheet.EndRow();
            }
        });
    }

    private static void WriteHsn(
        SaxWorkbookWriter workbook,
        string sheetName,
        IReadOnlyList<Gstr1HsnRow> rows,
        CancellationToken ct)
    {
        workbook.WriteSheet(sheetName, 0, SaxWorkbookWriter.UniformWidths(HsnHeaders.Length, 18), sheet =>
        {
            WriteHeaders(sheet, HsnHeaders);
            var row = 2;
            foreach (var item in rows)
            {
                ct.ThrowIfCancellationRequested();
                var totalValue = item.TaxableValue + item.Igst + item.Cgst + item.SgstUtgst + item.Cess;
                sheet.BeginRow(row++);
                sheet.WriteText(1, item.HsnSac, SaxStyle.Text);
                sheet.WriteText(2, item.Description, SaxStyle.Text);
                sheet.WriteText(3, item.Uqc, SaxStyle.Text);
                sheet.WriteNumber(4, item.Quantity, SaxStyle.Quantity);
                sheet.WriteNumber(5, totalValue, SaxStyle.Amount);
                sheet.WriteNumber(6, item.RatePercent, SaxStyle.DecimalShort);
                sheet.WriteNumber(7, item.TaxableValue, SaxStyle.Amount);
                sheet.WriteNumber(8, item.Igst, SaxStyle.Amount);
                sheet.WriteNumber(9, item.Cgst, SaxStyle.Amount);
                sheet.WriteNumber(10, item.SgstUtgst, SaxStyle.Amount);
                sheet.WriteNumber(11, item.Cess, SaxStyle.Amount);
                sheet.EndRow();
            }
        });
    }

    private static void WriteDocs(SaxWorkbookWriter workbook, IReadOnlyList<Gstr1DocumentSeries> rows, CancellationToken ct)
    {
        workbook.WriteSheet("docs", 0, SaxWorkbookWriter.UniformWidths(DocsHeaders.Length, 22), sheet =>
        {
            WriteHeaders(sheet, DocsHeaders);
            var row = 2;
            foreach (var item in rows)
            {
                ct.ThrowIfCancellationRequested();
                sheet.BeginRow(row++);
                sheet.WriteText(1, item.DocumentType, SaxStyle.Text);
                sheet.WriteText(2, item.From, SaxStyle.Text);
                sheet.WriteText(3, item.To, SaxStyle.Text);
                sheet.WriteInt(4, item.TotalCount, SaxStyle.Integer);
                sheet.WriteInt(5, item.CancelledCount, SaxStyle.Integer);
                sheet.EndRow();
            }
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

    private static void WriteDate(SaxSheetWriter sheet, int col, DateOnly date) =>
        sheet.WriteDate(col, date.ToDateTime(TimeOnly.MinValue), SaxStyle.DateShortMonth);

    private static void WritePos(SaxSheetWriter sheet, int col, string stateCode)
    {
        var state = GstStateCodes.Find(stateCode);
        var formatted = state is not null ? $"{state.Code}-{state.Name}" : stateCode;
        sheet.WriteText(col, formatted, SaxStyle.Text);
    }

    private static string ExempDescription(string supplyType) =>
        supplyType switch
        {
            "INTRB2B" => "Inter-State supplies to registered persons",
            "INTRAB2B" => "Intra-State supplies to registered persons",
            "INTRB2C" => "Inter-State supplies to unregistered persons",
            "INTRAB2C" => "Intra-State supplies to unregistered persons",
            _ => supplyType,
        };
}
