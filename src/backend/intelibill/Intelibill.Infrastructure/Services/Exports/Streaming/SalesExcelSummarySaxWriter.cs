using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Sales.Services;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal static class SalesExcelSummarySaxWriter
{
    public const string SheetName = "Sales Summary";
    private const int StreamingPageSize = 500;

    public static SummaryColumnPlan BuildColumnPlan(IReadOnlyList<decimal> gstRates, int headerRow)
    {
        var col = 1;
        var plan = new SummaryColumnPlan { HeaderRow = headerRow };

        plan.InvoiceNumberColumn = col++;
        plan.DateColumn = col++;
        plan.CustomerColumn = col++;
        plan.PaymentMethodColumn = col++;
        plan.PaidAmountColumn = AddFormulaColumn(plan, ref col);
        plan.DueAmountColumn = AddFormulaColumn(plan, ref col);
        plan.ReturnNumbersColumn = col++;
        plan.ReturnAmountColumn = AddFormulaColumn(plan, ref col);
        plan.CreditNoteAppliedAmountColumn = AddFormulaColumn(plan, ref col);
        plan.IssuedCreditNoteCodesColumn = col++;
        plan.IssuedCreditNoteAmountColumn = AddFormulaColumn(plan, ref col);
        plan.SalesTaxableColumn = AddFormulaColumn(plan, ref col);

        foreach (var rate in gstRates)
        {
            plan.SalesTaxableRateColumns[rate] = AddFormulaColumn(plan, ref col);
            plan.SalesTaxRateColumns[rate] = AddFormulaColumn(plan, ref col);
        }

        foreach (var rate in gstRates)
        {
            plan.ReturnTaxableRateColumns[rate] = AddFormulaColumn(plan, ref col);
            plan.ReturnTaxRateColumns[rate] = AddFormulaColumn(plan, ref col);
        }

        plan.NetTaxableColumn = AddFormulaColumn(plan, ref col);
        plan.NetSalesColumn = AddFormulaColumn(plan, ref col);
        plan.StatusColumn = col++;
        plan.CancellationReferenceColumn = col++;
        plan.CancellationDateColumn = col++;
        plan.CancellationAmountColumn = AddFormulaColumn(plan, ref col);
        plan.TotalColumnsEnd = col - 1;
        return plan;
    }

    public static void WriteFromDataset(
        SaxSheetWriter writer,
        SalesExportDatasetDto dataset,
        IReadOnlyList<decimal> gstRates,
        SummaryColumnPlan plan,
        CancellationToken cancellationToken)
    {
        SalesSaxMetadataWriter.WriteMetadata(writer, dataset.Metadata);
        WriteHeaders(writer, gstRates, plan.HeaderRow);

        var firstDataRow = plan.HeaderRow + 1;
        var dataRow = firstDataRow;
        var sums = new Dictionary<int, decimal>();

        foreach (var row in dataset.SummaryRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SalesExcelSummarySaxRowWriter.WriteSummaryRow(writer, row, plan, dataRow++, sums);
        }

        if (SalesExcelSummarySaxRowWriter.WriteEarlierReturnsFromDataset(writer, dataset, plan, dataRow, sums))
        {
            dataRow++;
        }

        foreach (var entry in dataset.CancellationAdjustments)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SalesExcelSummarySaxRowWriter.WriteCancellationRow(writer, entry, plan, dataRow++, sums);
        }

        SalesExcelSummarySaxRowWriter.WriteTotalsRow(
            writer, dataRow - firstDataRow, dataset.TaxBreakup, plan, firstDataRow, dataRow + 1, sums);
        writer.SetAutoFilter(plan.HeaderRow, plan.TotalColumnsEnd);
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public static async Task WriteFromSnapshotAsync(
        SaxSheetWriter writer,
        SalesExportMetadataDto metadata,
        IExportReadSnapshot snapshot,
        Guid shopId,
        ExportWindow window,
        IReadOnlyList<decimal> gstRates,
        SummaryColumnPlan plan,
        Dictionary<string, SalesReturnInvoiceRollup> returnRollups,
        SalesPeriodTotals totals,
        CancellationToken cancellationToken)
#pragma warning restore IB1004
    {
        SalesSaxMetadataWriter.WriteMetadata(writer, metadata);
        WriteHeaders(writer, gstRates, plan.HeaderRow);

        var firstDataRow = plan.HeaderRow + 1;
        var dataRow = firstDataRow;
        var sums = new Dictionary<int, decimal>();

        dataRow = await StreamSalesPagesAsync(
            writer, snapshot, (shopId, window, plan), returnRollups, (totals, dataRow, sums), cancellationToken);

        if (SalesExcelSummarySaxRowWriter.WriteEarlierReturnsFromRollups(writer, returnRollups, plan, dataRow, sums))
        {
            dataRow++;
        }

        dataRow = await StreamCancellationRowsAsync(
            writer, snapshot, (shopId, window), plan, (totals, dataRow, sums), cancellationToken);

        SalesExcelSummarySaxRowWriter.WriteTotalsRow(
            writer, dataRow - firstDataRow, totals.ToTaxBreakupList(), plan, firstDataRow, dataRow + 1, sums);
        writer.SetAutoFilter(plan.HeaderRow, plan.TotalColumnsEnd);
    }

    private static async Task<int> StreamSalesPagesAsync(
        SaxSheetWriter writer,
        IExportReadSnapshot snapshot,
        (Guid ShopId, ExportWindow Window, SummaryColumnPlan Plan) report,
        Dictionary<string, SalesReturnInvoiceRollup> returnRollups,
        (SalesPeriodTotals Totals, int DataRow, Dictionary<int, decimal> Sums) progress,
        CancellationToken cancellationToken)
    {
        var (shopId, window, plan) = report;
        var (totals, dataRow, sums) = progress;
        ExportCursor? cursor = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await snapshot.ReadPageAsync(
                shopId,
                window,
                SalesExportLevel.Summary,
                cursor,
                StreamingPageSize,
                cancellationToken);

            totals.AddTaxBreakup(page.TaxBreakup);
            foreach (var rawRow in page.SummaryRows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                totals.OriginalInvoiceCount++;
                totals.IssuedSalesTotal += rawRow.TotalAmount;
                var row = returnRollups.TryGetValue(rawRow.InvoiceNumber, out var rollup)
                    ? rollup.ApplyTo(rawRow)
                    : rawRow;
                SalesExcelSummarySaxRowWriter.WriteSummaryRow(writer, row, plan, dataRow++, sums);
            }

            if (page.IsComplete || page.NextCursor is null || page.NextCursor.Stream != ExportSource.Sales)
            {
                break;
            }

            cursor = page.NextCursor;
        }

        return dataRow;
    }

    private static async Task<int> StreamCancellationRowsAsync(
        SaxSheetWriter writer,
        IExportReadSnapshot snapshot,
        (Guid ShopId, ExportWindow Window) period,
        SummaryColumnPlan plan,
        (SalesPeriodTotals Totals, int DataRow, Dictionary<int, decimal> Sums) progress,
        CancellationToken cancellationToken)
    {
        var (shopId, window) = period;
        var (totals, dataRow, sums) = progress;
        var cursor = new ExportCursor(ExportSource.Cancellations);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await snapshot.ReadPageAsync(
                shopId,
                window,
                SalesExportLevel.Summary,
                cursor,
                StreamingPageSize,
                cancellationToken);

            totals.AddTaxBreakup(page.TaxBreakup);
            foreach (var entry in page.CancellationAdjustments)
            {
                cancellationToken.ThrowIfCancellationRequested();
                totals.CancellationCount++;
                totals.CancellationTotal += entry.TotalAmount;
                SalesExcelSummarySaxRowWriter.WriteCancellationRow(writer, entry, plan, dataRow++, sums);
            }

            if (page.IsComplete || page.NextCursor is null || page.NextCursor.Stream != ExportSource.Cancellations)
            {
                break;
            }

            cursor = page.NextCursor;
        }

        return dataRow;
    }

    private static void WriteHeaders(SaxSheetWriter writer, IReadOnlyList<decimal> gstRates, int headerRow)
    {
        writer.BeginRow(headerRow);
        var col = 1;
        writer.WriteText(col++, "Invoice #", SaxStyle.Header);
        writer.WriteText(col++, "Date", SaxStyle.Header);
        writer.WriteText(col++, "Customer", SaxStyle.Header);
        writer.WriteText(col++, "Payment Method", SaxStyle.Header);
        writer.WriteText(col++, "Paid Amount", SaxStyle.Header);
        writer.WriteText(col++, "Due Amount", SaxStyle.Header);
        writer.WriteText(col++, "Return #", SaxStyle.Header);
        writer.WriteText(col++, "Return Amount", SaxStyle.Header);
        writer.WriteText(col++, "Credit Note Applied", SaxStyle.Header);
        writer.WriteText(col++, "Credit Note Issued", SaxStyle.Header);
        writer.WriteText(col++, "Credit Note Issued Amount", SaxStyle.Header);
        writer.WriteText(col++, "Sales Taxable", SaxStyle.Header);

        foreach (var rate in gstRates)
        {
            var label = SalesExcelSummaryRenderer.FormatRate(rate);
            writer.WriteText(col++, $"Sales Taxable {label}%", SaxStyle.Header);
            writer.WriteText(col++, $"Sales GST {label}%", SaxStyle.Header);
        }

        foreach (var rate in gstRates)
        {
            var label = SalesExcelSummaryRenderer.FormatRate(rate);
            writer.WriteText(col++, $"Return Taxable {label}%", SaxStyle.Header);
            writer.WriteText(col++, $"Return GST {label}%", SaxStyle.Header);
        }

        writer.WriteText(col++, "Net Taxable", SaxStyle.Header);
        writer.WriteText(col++, "Net Sales Amount", SaxStyle.Header);
        writer.WriteText(col++, "Status", SaxStyle.Header);
        writer.WriteText(col++, "Cancellation / original invoice", SaxStyle.Header);
        writer.WriteText(col++, "Cancellation date", SaxStyle.Header);
        writer.WriteText(col, "Cancellation amount", SaxStyle.Header);
        writer.EndRow();
    }

    private static int AddFormulaColumn(SummaryColumnPlan plan, ref int col)
    {
        var current = col++;
        plan.TotalFormulaColumns.Add(current);
        return current;
    }
}
