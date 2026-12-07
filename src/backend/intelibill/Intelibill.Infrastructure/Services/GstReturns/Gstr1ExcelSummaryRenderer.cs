using ClosedXML.Excel;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Domain.Common;

namespace Intelibill.Infrastructure.Services.GstReturns;

internal static class Gstr1ExcelSummaryRenderer
{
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

    public static void Render(XLWorkbook workbook, Gstr1Report report, CancellationToken cancellationToken)
    {
        RenderExemp(workbook, report.Exemp, cancellationToken);
        RenderHsn(workbook, "hsn(b2b)", report.HsnB2b, cancellationToken);
        RenderHsn(workbook, "hsn(b2c)", report.HsnB2c, cancellationToken);
        RenderDocs(workbook, report.Docs, cancellationToken);
    }

    internal static void WriteHeaders(IXLWorksheet sheet, IReadOnlyList<string> headers)
    {
        for (var col = 0; col < headers.Count; col++)
        {
            var cell = sheet.Cell(1, col + 1);
            cell.Value = headers[col];
            cell.Style.Font.Bold = true;
        }
    }

    internal static void SetText(IXLCell cell, string value)
    {
        cell.Style.NumberFormat.Format = "@";
        cell.Value = value;
    }

    internal static void SetDate(IXLCell cell, DateOnly date)
    {
        cell.Value = date.ToDateTime(TimeOnly.MinValue);
        cell.Style.DateFormat.Format = "dd-MMM-yyyy";
    }

    internal static void SetPos(IXLCell cell, string stateCode)
    {
        var state = GstStateCodes.Find(stateCode);
        var formatted = state is not null ? $"{state.Code}-{state.Name}" : stateCode;
        SetText(cell, formatted);
    }

    internal static void SetMoney(IXLCell cell, decimal value)
    {
        cell.Value = value;
        cell.Style.NumberFormat.Format = "#,##0.00";
    }

    internal static void SetRate(IXLCell cell, decimal value)
    {
        cell.Value = value;
        cell.Style.NumberFormat.Format = "0.##";
    }

    internal static void SetQuantity(IXLCell cell, decimal value)
    {
        cell.Value = value;
        cell.Style.NumberFormat.Format = "0.###";
    }

    private static void RenderExemp(
        XLWorkbook workbook,
        IReadOnlyList<Gstr1NilRow> rows,
        CancellationToken cancellationToken)
    {
        var sheet = workbook.Worksheets.Add("exemp");
        WriteHeaders(sheet, ExempHeaders);

        var row = 2;
        foreach (var item in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SetText(sheet.Cell(row, 1), ExempDescription(item.SupplyType));
            SetMoney(sheet.Cell(row, 2), item.NilRated);
            SetMoney(sheet.Cell(row, 3), item.Exempt);
            SetMoney(sheet.Cell(row, 4), item.NonGst);
            row++;
        }
    }

    private static void RenderHsn(
        XLWorkbook workbook,
        string sheetName,
        IReadOnlyList<Gstr1HsnRow> rows,
        CancellationToken cancellationToken)
    {
        var sheet = workbook.Worksheets.Add(sheetName);
        WriteHeaders(sheet, HsnHeaders);

        var row = 2;
        foreach (var item in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var totalValue = item.TaxableValue + item.Igst + item.Cgst + item.SgstUtgst + item.Cess;
            SetText(sheet.Cell(row, 1), item.HsnSac);
            SetText(sheet.Cell(row, 2), item.Description);
            SetText(sheet.Cell(row, 3), item.Uqc);
            SetQuantity(sheet.Cell(row, 4), item.Quantity);
            SetMoney(sheet.Cell(row, 5), totalValue);
            SetRate(sheet.Cell(row, 6), item.RatePercent);
            SetMoney(sheet.Cell(row, 7), item.TaxableValue);
            SetMoney(sheet.Cell(row, 8), item.Igst);
            SetMoney(sheet.Cell(row, 9), item.Cgst);
            SetMoney(sheet.Cell(row, 10), item.SgstUtgst);
            SetMoney(sheet.Cell(row, 11), item.Cess);
            row++;
        }
    }

    private static void RenderDocs(
        XLWorkbook workbook,
        IReadOnlyList<Gstr1DocumentSeries> rows,
        CancellationToken cancellationToken)
    {
        var sheet = workbook.Worksheets.Add("docs");
        WriteHeaders(sheet, DocsHeaders);

        var row = 2;
        foreach (var item in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SetText(sheet.Cell(row, 1), item.DocumentType);
            SetText(sheet.Cell(row, 2), item.From);
            SetText(sheet.Cell(row, 3), item.To);
            sheet.Cell(row, 4).Value = item.TotalCount;
            sheet.Cell(row, 5).Value = item.CancelledCount;
            row++;
        }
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
