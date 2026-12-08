using ClosedXML.Excel;
using Intelibill.Application.Features.GstReturns.Gstr3b;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed class Gstr3bExcelRenderer : IGstr3bExcelRenderer
{
    private static readonly XLColor HeaderColor = XLColor.FromHtml("#2D4A87");
    private static readonly XLColor PortalColor = XLColor.FromHtml("#ECEEF1");
    private static readonly XLColor DifferenceColor = XLColor.FromHtml("#FDE8C5");

    public byte[] Render(Gstr3bExportData data, CancellationToken ct)
    {
        using var workbook = BuildWorkbook(data, ct);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        ct.ThrowIfCancellationRequested();
        return stream.ToArray();
    }

    public Task WriteToStreamAsync(Gstr3bExportData data, Stream destination, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(destination);
        using var workbook = BuildWorkbook(data, ct);
        workbook.SaveAs(destination);
        ct.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    private static XLWorkbook BuildWorkbook(Gstr3bExportData data, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var workbook = new XLWorkbook();
        foreach (var table in Gstr3bExportPresentation.Build(data))
        {
            ct.ThrowIfCancellationRequested();
            WriteSheet(workbook.Worksheets.Add(table.Title), table, ct);
        }

        return workbook;
    }

    private static void WriteSheet(IXLWorksheet sheet, Gstr3bExportTable table, CancellationToken ct)
    {
        var row = WriteHeaders(sheet, table);
        sheet.SheetView.FreezeRows(row - 1);

        foreach (var item in table.Rows)
        {
            ct.ThrowIfCancellationRequested();
            WriteRow(sheet, row, item);
            row++;
        }

        if (row == (table.HasGroups ? 3 : 2))
        {
            sheet.Cell(row, 1).Value = "None recorded";
            row++;
        }

        sheet.Rows(1, row - 1).AdjustToContents();
    }

    private static int WriteHeaders(IXLWorksheet sheet, Gstr3bExportTable table)
    {
        var row = table.HasGroups ? 2 : 1;
        if (table.HasGroups)
        {
            foreach (var group in table.Groups().Where(group => group.Label is not null))
            {
                var first = group.Start + 1;
                sheet.Range(1, first, 1, group.Start + group.Count).Merge().FirstCell().Value = group.Label;
            }

            sheet.Row(1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        for (var index = 0; index < table.Columns.Count; index++)
        {
            var column = table.Columns[index];
            sheet.Column(index + 1).Width = column.Width;
            sheet.Cell(row, index + 1).Value = column.Label;
        }

        var headerStyle = sheet.Range(1, 1, row, table.Columns.Count).Style;
        headerStyle.Font.Bold = true;
        headerStyle.Font.FontColor = XLColor.White;
        headerStyle.Fill.BackgroundColor = HeaderColor;
        headerStyle.Alignment.WrapText = true;
        return row + 1;
    }

    private static void WriteRow(IXLWorksheet sheet, int row, Gstr3bExportRow item)
    {
        var rowStyle = sheet.Range(row, 1, row, item.Cells.Count).Style;
        rowStyle.Alignment.WrapText = true;
        rowStyle.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        if (item.PortalOnly)
        {
            rowStyle.Fill.BackgroundColor = PortalColor;
        }

        for (var index = 0; index < item.Cells.Count; index++)
        {
            var value = item.Cells[index];
            var cell = sheet.Cell(row, index + 1);

            if (value.Number is { } number)
            {
                cell.Value = number;
                cell.Style.NumberFormat.Format = value.Format;
            }
            else if (value.Text is { } text)
            {
                cell.Value = text;
            }

            if (value.Highlight)
            {
                cell.Style.Fill.BackgroundColor = DifferenceColor;
            }
        }
    }
}
