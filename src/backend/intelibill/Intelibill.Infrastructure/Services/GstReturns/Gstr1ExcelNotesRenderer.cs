using ClosedXML.Excel;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;

namespace Intelibill.Infrastructure.Services.GstReturns;

internal static class Gstr1ExcelNotesRenderer
{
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

    public static void Render(XLWorkbook workbook, Gstr1Report report, CancellationToken cancellationToken)
    {
        RenderCdnr(workbook, report.Cdnr, cancellationToken);
        RenderCdnur(workbook, report.Cdnur, cancellationToken);
    }

    private static void RenderCdnr(
        XLWorkbook workbook,
        IReadOnlyList<Gstr1CreditNote> notes,
        CancellationToken cancellationToken)
    {
        var sheet = workbook.Worksheets.Add("cdnr");
        Gstr1ExcelSummaryRenderer.WriteHeaders(sheet, CdnrHeaders);

        var row = 2;
        foreach (var note in notes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var item in note.Items)
            {
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 1), note.RecipientGstin ?? string.Empty);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 2), note.RecipientName ?? string.Empty);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 3), note.NoteNumber);
                Gstr1ExcelSummaryRenderer.SetDate(sheet.Cell(row, 4), note.NoteDate);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 5), "C");
                Gstr1ExcelSummaryRenderer.SetPos(sheet.Cell(row, 6), note.PlaceOfSupply);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 7), note.ReverseCharge ? "Y" : "N");
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 8), "Regular B2B");
                Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(row, 9), note.NoteValue);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 10), string.Empty);
                Gstr1ExcelSummaryRenderer.SetRate(sheet.Cell(row, 11), item.RatePercent);
                Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(row, 12), item.TaxableValue);
                Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(row, 13), item.Cess);
                row++;
            }
        }
    }

    private static void RenderCdnur(
        XLWorkbook workbook,
        IReadOnlyList<Gstr1CreditNote> notes,
        CancellationToken cancellationToken)
    {
        var sheet = workbook.Worksheets.Add("cdnur");
        Gstr1ExcelSummaryRenderer.WriteHeaders(sheet, CdnurHeaders);

        var row = 2;
        foreach (var note in notes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var item in note.Items)
            {
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 1), note.SupplyCategory);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 2), note.NoteNumber);
                Gstr1ExcelSummaryRenderer.SetDate(sheet.Cell(row, 3), note.NoteDate);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 4), "C");
                Gstr1ExcelSummaryRenderer.SetPos(sheet.Cell(row, 5), note.PlaceOfSupply);
                Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(row, 6), note.NoteValue);
                Gstr1ExcelSummaryRenderer.SetText(sheet.Cell(row, 7), string.Empty);
                Gstr1ExcelSummaryRenderer.SetRate(sheet.Cell(row, 8), item.RatePercent);
                Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(row, 9), item.TaxableValue);
                Gstr1ExcelSummaryRenderer.SetMoney(sheet.Cell(row, 10), item.Cess);
                row++;
            }
        }
    }
}
