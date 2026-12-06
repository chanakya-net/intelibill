using ClosedXML.Excel;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;

namespace Intelibill.Infrastructure.Services.GstReturns;

internal static class Gstr1ExcelB2Renderer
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

    public static void Render(XLWorkbook workbook, Gstr1Report report, CancellationToken cancellationToken)
    {
        RenderB2b(workbook, report.B2b, cancellationToken);
        RenderB2cl(workbook, report.B2cl, cancellationToken);
        RenderB2cs(workbook, report.B2cs, cancellationToken);
    }

    private static void RenderB2b(
        XLWorkbook workbook,
        IReadOnlyList<Gstr1B2bInvoice> invoices,
        CancellationToken cancellationToken)
    {
        var sheet = workbook.Worksheets.Add("b2b,sez,de");
        Gstr1ExcelSummaryRenderer.WriteHeaders(sheet, B2bHeaders);

        var row = 2;
        foreach (var inv in invoices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var item in inv.Items)
            {
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 1), inv.RecipientGstin);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 2), inv.RecipientName ?? string.Empty);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 3), inv.InvoiceNumber);
                Gstr1ExcelSummaryRenderer.SetDate(sheet.Cell(row, 4), inv.InvoiceDate);
                Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(row, 5), inv.InvoiceValue);
                Gstr1ExcelSummaryRenderer.SetPos(sheet.Cell(row, 6), inv.PlaceOfSupply);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 7), inv.ReverseCharge ? "Y" : "N");
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 8), string.Empty);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 9), "Regular B2B");
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 10), string.Empty);
                Gstr1ExcelSummaryRenderer.SetRate(sheet.Cell(row, 11), item.RatePercent);
                Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(row, 12), item.TaxableValue);
                Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(row, 13), item.Cess);
                row++;
            }
        }
    }

    private static void RenderB2cl(
        XLWorkbook workbook,
        IReadOnlyList<Gstr1B2clInvoice> invoices,
        CancellationToken cancellationToken)
    {
        var sheet = workbook.Worksheets.Add("b2cl");
        Gstr1ExcelSummaryRenderer.WriteHeaders(sheet, B2clHeaders);

        var row = 2;
        foreach (var inv in invoices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var item in inv.Items)
            {
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 1), inv.InvoiceNumber);
                Gstr1ExcelSummaryRenderer.SetDate(sheet.Cell(row, 2), inv.InvoiceDate);
                Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(row, 3), inv.InvoiceValue);
                Gstr1ExcelSummaryRenderer.SetPos(sheet.Cell(row, 4), inv.PlaceOfSupply);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 5), string.Empty);
                Gstr1ExcelSummaryRenderer.SetRate(sheet.Cell(row, 6), item.RatePercent);
                Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(row, 7), item.TaxableValue);
                Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(row, 8), item.Cess);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 9), string.Empty);
                row++;
            }
        }
    }

    private static void RenderB2cs(
        XLWorkbook workbook,
        IReadOnlyList<Gstr1B2csRow> rows,
        CancellationToken cancellationToken)
    {
        var sheet = workbook.Worksheets.Add("b2cs");
        Gstr1ExcelSummaryRenderer.WriteHeaders(sheet, B2csHeaders);

        var rowIndex = 2;
        foreach (var item in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(rowIndex, 1), item.Type);
            Gstr1ExcelSummaryRenderer.SetPos(sheet.Cell(rowIndex, 2), item.PlaceOfSupply);
            Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(rowIndex, 3), string.Empty);
            Gstr1ExcelSummaryRenderer.SetRate(sheet.Cell(rowIndex, 4), item.RatePercent);
            Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(rowIndex, 5), item.TaxableValue);
            Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(rowIndex, 6), item.Cess);
            Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(rowIndex, 7), string.Empty);
            rowIndex++;
        }
    }
}
