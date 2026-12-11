using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Sales.Services;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal static class SalesExcelLineItemSaxWriter
{
    public const string SheetName = "Sales Line Items";
    public const int ColumnCount = 19;
    private const int StreamingPageSize = 500;

    private static readonly string[] Headers =
    [
        "Invoice #",
        "Date",
        "Customer",
        "Item Name",
        "Quantity",
        "Sales Price",
        "Item Discount",
        "Sale Discount",
        "Tax Rate %",
        "Taxable Amount",
        "Tax Amount",
        "Line Total",
        "Inclusive Tax",
        "Returned Quantity",
        "Return Status",
        "Return Numbers",
        "Status",
        "Cancellation reference",
        "Cancellation date",
    ];

    private static readonly HashSet<int> FormulaColumns = [5, 7, 8, 10, 11, 12];

    public static void WriteFromDataset(
        SaxSheetWriter writer,
        SalesExportDatasetDto dataset,
        CancellationToken cancellationToken)
    {
        SalesSaxMetadataWriter.WriteMetadata(writer, dataset.Metadata);
        WriteHeaders(writer, SalesSaxMetadataWriter.HeaderRowNumber);

        var firstDataRow = SalesSaxMetadataWriter.HeaderRowNumber + 1;
        var dataRow = firstDataRow;
        var sums = new Dictionary<int, decimal>();

        foreach (var row in dataset.LineItemRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WriteRow(writer, row, dataRow++, sums);
        }

        WriteTotalsRow(writer, dataRow - firstDataRow, firstDataRow, dataRow + 1, sums);
        writer.SetAutoFilter(SalesSaxMetadataWriter.HeaderRowNumber, ColumnCount);
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public static async Task WriteFromSnapshotAsync(
        SaxSheetWriter writer,
        SalesExportMetadataDto metadata,
        IExportReadSnapshot snapshot,
        Guid shopId,
        ExportWindow window,
        SalesPeriodTotals totals,
        CancellationToken cancellationToken)
#pragma warning restore IB1004
    {
        SalesSaxMetadataWriter.WriteMetadata(writer, metadata);
        WriteHeaders(writer, SalesSaxMetadataWriter.HeaderRowNumber);

        var firstDataRow = SalesSaxMetadataWriter.HeaderRowNumber + 1;
        var dataRow = firstDataRow;
        var sums = new Dictionary<int, decimal>();

        ExportCursor? cursor = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await snapshot.ReadPageAsync(
                shopId,
                window,
                SalesExportLevel.LineItems,
                cursor,
                StreamingPageSize,
                cancellationToken);

            totals.AddTaxBreakup(page.TaxBreakup);
            foreach (var summary in page.SummaryRows)
            {
                totals.OriginalInvoiceCount++;
                totals.IssuedSalesTotal += summary.TotalAmount;
            }

            foreach (var row in page.LineItemRows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                WriteRow(writer, row, dataRow++, sums);
            }

            if (page.IsComplete || page.NextCursor is null || page.NextCursor.Stream != ExportSource.Sales)
            {
                break;
            }

            cursor = page.NextCursor;
        }

        WriteTotalsRow(writer, dataRow - firstDataRow, firstDataRow, dataRow + 1, sums);
        writer.SetAutoFilter(SalesSaxMetadataWriter.HeaderRowNumber, ColumnCount);
    }

    private static void WriteHeaders(SaxSheetWriter writer, int headerRow)
    {
        writer.BeginRow(headerRow);
        for (var i = 0; i < Headers.Length; i++)
        {
            writer.WriteText(i + 1, Headers[i], SaxStyle.Header);
        }

        writer.EndRow();
    }

    private static void WriteRow(
        SaxSheetWriter writer,
        SalesExportLineItemRowDto row,
        int rowNumber,
        Dictionary<int, decimal> sums)
    {
        writer.BeginRow(rowNumber);
        writer.WriteText(1, row.InvoiceNumber, SaxStyle.Default);
        writer.WriteDate(2, row.BusinessDate.ToDateTime(TimeOnly.MinValue), SaxStyle.Date);
        writer.WriteText(3, row.CustomerName ?? string.Empty, SaxStyle.Default);
        writer.WriteText(4, row.ItemName, SaxStyle.Default);
        WriteSummed(writer, 5, row.SalesQuantity, sums);
        writer.WriteNumber(6, row.SalesPrice, SaxStyle.Amount);
        WriteSummed(writer, 7, row.ItemDiscountAmount, sums);
        WriteSummed(writer, 8, row.SaleDiscountAmount, sums);
        writer.WriteNumber(9, row.TaxRatePercent, SaxStyle.Percent);
        WriteSummed(writer, 10, row.TaxableAmount, sums);
        WriteSummed(writer, 11, row.TaxAmount, sums);
        WriteSummed(writer, 12, row.LineTotal, sums);
        writer.WriteText(13, row.IsPriceIncludingTax ? "Yes" : "No", SaxStyle.Default);
        writer.WriteNumber(14, row.ReturnedQuantity, SaxStyle.Amount);
        writer.WriteText(15, row.ReturnStatus ?? string.Empty, SaxStyle.Default);
        writer.WriteText(16, row.ReturnNumbers ?? string.Empty, SaxStyle.Default);
        writer.WriteText(17, row.Status, SaxStyle.Default);
        if (row.CancellationReference is not null)
        {
            writer.WriteText(18, row.CancellationReference, SaxStyle.Default);
        }

        if (row.CancellationBusinessDate is { } cancelledOn)
        {
            writer.WriteDate(19, cancelledOn.ToDateTime(TimeOnly.MinValue), SaxStyle.Date);
        }

        writer.EndRow();
    }

    private static void WriteTotalsRow(
        SaxSheetWriter writer,
        int dataRowCount,
        int firstDataRow,
        int totalsRow,
        Dictionary<int, decimal> sums)
    {
        var lastDataRow = Math.Max(firstDataRow, totalsRow - 1);
        var hasData = dataRowCount > 0;

        writer.BeginRow(totalsRow);
        for (var col = 1; col <= ColumnCount; col++)
        {
            if (col == 1)
            {
                writer.WriteText(1, "TOTALS", SaxStyle.TotalsLabel);
            }
            else if (FormulaColumns.Contains(col))
            {
                WriteFormulaOrZero(writer, col, hasData, firstDataRow, lastDataRow, sums.GetValueOrDefault(col));
            }
            else
            {
                writer.WriteBlank(col, SaxStyle.TotalsBlank);
            }
        }

        writer.EndRow();
    }

    private static void WriteFormulaOrZero(
        SaxSheetWriter writer,
        int col,
        bool hasData,
        int firstDataRow,
        int lastDataRow,
        decimal cachedTotal)
    {
        if (hasData)
        {
            var letter = SaxSheetWriter.GetColumnLetter(col);
            writer.WriteFormula(col, $"SUM({letter}{firstDataRow}:{letter}{lastDataRow})", cachedTotal, SaxStyle.TotalsAmount);
        }
        else
        {
            writer.WriteNumber(col, 0m, SaxStyle.TotalsAmount);
        }
    }

    private static void WriteSummed(SaxSheetWriter writer, int col, decimal value, Dictionary<int, decimal> sums)
    {
        writer.WriteNumber(col, value, SaxStyle.Amount);
        sums[col] = sums.GetValueOrDefault(col) + value;
    }
}
