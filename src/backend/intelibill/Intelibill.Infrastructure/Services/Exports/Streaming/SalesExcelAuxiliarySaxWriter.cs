using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Domain.Enums;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal static class SalesExcelAuxiliarySaxWriter
{
    public const string ReturnAdjustmentsSheetName = SalesExcelReturnAdjustmentsRenderer.SheetName;
    public const string CancellationsSheetName = "Sale Cancellations";
    public const string PeriodTotalsSheetName = "Period Totals";
    public const int ReturnAdjustmentsColumnCount = 15;
    public const int CancellationsColumnCount = 16;

    private const int FirstReturnAmountColumn = 6;
    private const int LastReturnAmountColumn = 13;
    private const int StreamingPageSize = 500;

    private static readonly string[] ReturnHeaders =
    [
        "Posting Date",
        "Entry",
        "Return #",
        "Invoice #",
        "Customer",
        "Original Returned Value",
        "Financial Adjustment",
        "Taxable Adjustment",
        "GST Adjustment",
        "Non-tax Adjustment",
        "Receivable Reduction",
        "Store Credit Issued",
        "External Refund",
        "Credit Note",
        "Policy",
    ];

    private static readonly string[] CancellationHeaders =
    [
        "Reference",
        "Date",
        "Original invoice",
        "Original date",
        "Original seller",
        "Original buyer",
        "Reason",
        "Revenue reversal",
        "COGS reversal",
        "Due reduction",
        "Confirmed cash refund",
        "Description",
        "Recovered quantity",
        "UQC",
        "Line recorded cost",
        "Disclaimer",
    ];

    public static void WriteReturnAdjustmentsFromDataset(
        SaxSheetWriter writer,
        SalesExportDatasetDto dataset,
        CancellationToken cancellationToken)
    {
        SalesSaxMetadataWriter.WriteMetadata(writer, dataset.Metadata);
        WriteReturnHeaders(writer, SalesSaxMetadataWriter.HeaderRowNumber);

        var firstDataRow = SalesSaxMetadataWriter.HeaderRowNumber + 1;
        var row = firstDataRow;
        var sums = new decimal[8];

        foreach (var entry in dataset.ReturnAdjustments)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WriteReturnRow(writer, entry, row++, sums);
        }

        WriteReturnTotalsRow(writer, row - firstDataRow, firstDataRow, row + 1, sums);
        writer.SetAutoFilter(SalesSaxMetadataWriter.HeaderRowNumber, ReturnAdjustmentsColumnCount);
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public static async Task WriteReturnAdjustmentsFromSnapshotAsync(
        SaxSheetWriter writer,
        SalesExportMetadataDto metadata,
        IExportReadSnapshot snapshot,
        Guid shopId,
        ExportWindow window,
        Dictionary<string, SalesReturnInvoiceRollup>? rollupsByInvoice,
        SalesPeriodTotals totals,
        CancellationToken cancellationToken)
#pragma warning restore IB1004
    {
        SalesSaxMetadataWriter.WriteMetadata(writer, metadata);
        WriteReturnHeaders(writer, SalesSaxMetadataWriter.HeaderRowNumber);

        var firstDataRow = SalesSaxMetadataWriter.HeaderRowNumber + 1;
        var row = firstDataRow;
        var sums = new decimal[8];
        var cursor = new ExportCursor(ExportSource.Returns);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await snapshot.ReadPageAsync(
                shopId,
                window,
                metadata.ExportLevel,
                cursor,
                StreamingPageSize,
                cancellationToken);

            totals.AddTaxBreakup(page.TaxBreakup);
            foreach (var entry in page.ReturnAdjustments)
            {
                cancellationToken.ThrowIfCancellationRequested();
                totals.ReturnFinancialTotal += entry.FinancialAdjustment;
                RecordInvoiceRollup(rollupsByInvoice, entry);
                WriteReturnRow(writer, entry, row++, sums);
            }

            if (page.IsComplete || page.NextCursor is null || page.NextCursor.Stream != ExportSource.Returns)
            {
                break;
            }

            cursor = page.NextCursor;
        }

        WriteReturnTotalsRow(writer, row - firstDataRow, firstDataRow, row + 1, sums);
        writer.SetAutoFilter(SalesSaxMetadataWriter.HeaderRowNumber, ReturnAdjustmentsColumnCount);
    }

    private static void RecordInvoiceRollup(
        Dictionary<string, SalesReturnInvoiceRollup>? rollupsByInvoice,
        ReturnAdjustmentEntry entry)
    {
        if (rollupsByInvoice is null)
        {
            return;
        }

        if (!rollupsByInvoice.TryGetValue(entry.InvoiceNumber, out var rollup))
        {
            rollup = new SalesReturnInvoiceRollup();
            rollupsByInvoice[entry.InvoiceNumber] = rollup;
        }

        rollup.Add(entry);
    }

    public static void WriteCancellationsFromList(
        SaxSheetWriter writer,
        IReadOnlyList<SaleCancellationAdjustmentEntry> adjustments,
        CancellationToken cancellationToken)
    {
        WriteCancellationHeaders(writer);
        var row = 2;
        foreach (var entry in adjustments)
        {
            cancellationToken.ThrowIfCancellationRequested();
            row = WriteCancellationEntry(writer, entry, row, cancellationToken);
        }
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public static async Task WriteCancellationsFromSnapshotAsync(
        SaxSheetWriter writer,
        IExportReadSnapshot snapshot,
        Guid shopId,
        ExportWindow window,
        string level,
        ExportPage? firstPage,
        SalesPeriodTotals? totalsToAccumulate,
        CancellationToken cancellationToken)
#pragma warning restore IB1004
    {
        WriteCancellationHeaders(writer);
        var row = 2;
        ExportPage? page = firstPage;
        var cursor = new ExportCursor(ExportSource.Cancellations);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            page ??= await snapshot.ReadPageAsync(shopId, window, level, cursor, StreamingPageSize, cancellationToken);

            if (totalsToAccumulate is not null)
            {
                totalsToAccumulate.AddTaxBreakup(page.TaxBreakup);
            }

            foreach (var entry in page.CancellationAdjustments)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (totalsToAccumulate is not null)
                {
                    totalsToAccumulate.CancellationCount++;
                    totalsToAccumulate.CancellationTotal += entry.TotalAmount;
                }

                row = WriteCancellationEntry(writer, entry, row, cancellationToken);
            }

            if (page.IsComplete || page.NextCursor is null || page.NextCursor.Stream != ExportSource.Cancellations)
            {
                break;
            }

            cursor = page.NextCursor;
            page = null;
        }
    }

    public static void WritePeriodTotals(SaxSheetWriter writer, SalesPeriodTotals totals)
    {
        var netSales = totals.IssuedSalesTotal - totals.ReturnFinancialTotal - totals.CancellationTotal;
        WritePeriodTotalInt(writer, 1, "Original invoices", totals.OriginalInvoiceCount);
        WritePeriodTotalAmount(writer, 2, "Issued sales", totals.IssuedSalesTotal);
        WritePeriodTotalAmount(writer, 3, "Ordinary return adjustments", totals.ReturnFinancialTotal);
        WritePeriodTotalAmount(writer, 4, "Cancellations", totals.CancellationTotal);
        WritePeriodTotalAmount(writer, 5, "Net sales", netSales);
        WritePeriodTotalAmount(writer, 6, "Net taxable revenue", totals.NetTaxableRevenue);
        WritePeriodTotalAmount(writer, 7, "Net tax", totals.NetTax);
    }

    private static void WriteReturnHeaders(SaxSheetWriter writer, int headerRow)
    {
        writer.BeginRow(headerRow);
        for (var i = 0; i < ReturnHeaders.Length; i++)
        {
            writer.WriteText(i + 1, ReturnHeaders[i], SaxStyle.Header);
        }

        writer.EndRow();
    }

    private static void WriteReturnRow(SaxSheetWriter writer, ReturnAdjustmentEntry entry, int rowNumber, decimal[] sums)
    {
        writer.BeginRow(rowNumber);
        writer.WriteDate(1, entry.BusinessDate.ToDateTime(TimeOnly.MinValue), SaxStyle.Date);
        writer.WriteText(2, entry.IsReversal ? "Void reversal" : "Return", SaxStyle.Default);
        writer.WriteText(3, entry.ReturnNumber, SaxStyle.Default);
        writer.WriteText(4, entry.InvoiceNumber, SaxStyle.Default);
        writer.WriteText(5, entry.CustomerName ?? string.Empty, SaxStyle.Default);

        ReadOnlySpan<decimal> amounts =
        [
            entry.OriginalReturnedGross,
            entry.FinancialAdjustment,
            entry.TaxableAdjustment,
            entry.TaxAdjustment,
            entry.NonTaxAdjustment,
            entry.SettledBy(ReturnSettlementKind.ReceivableReduction),
            entry.SettledBy(ReturnSettlementKind.StoreCreditIssued),
            entry.SettledBy(ReturnSettlementKind.ExternalRefund),
        ];
        for (var i = 0; i < amounts.Length; i++)
        {
            sums[i] += amounts[i];
            writer.WriteNumber(FirstReturnAmountColumn + i, amounts[i], SaxStyle.Amount);
        }

        var creditNotes = string.Join(
            ", ",
            entry.Settlements
                .Select(s => s.CreditNoteCode)
                .Where(code => !string.IsNullOrWhiteSpace(code))
                .Distinct());
        writer.WriteText(14, creditNotes, SaxStyle.Default);
        writer.WriteText(15, entry.PolicyVersion, SaxStyle.Default);
        writer.EndRow();
    }

    private static void WriteReturnTotalsRow(
        SaxSheetWriter writer,
        int dataRowCount,
        int firstDataRow,
        int totalsRow,
        decimal[] sums)
    {
        var lastDataRow = firstDataRow + dataRowCount - 1;
        writer.BeginRow(totalsRow);
        for (var col = 1; col <= ReturnAdjustmentsColumnCount; col++)
        {
            if (col == 1)
            {
                writer.WriteText(1, "TOTALS", SaxStyle.TotalsLabel);
            }
            else if (col is >= FirstReturnAmountColumn and <= LastReturnAmountColumn)
            {
                var sumValue = sums[col - FirstReturnAmountColumn];
                if (dataRowCount > 0)
                {
                    var letter = SaxSheetWriter.GetColumnLetter(col);
                    writer.WriteFormula(col, $"SUM({letter}{firstDataRow}:{letter}{lastDataRow})", sumValue, SaxStyle.TotalsAmount);
                }
                else
                {
                    writer.WriteNumber(col, 0m, SaxStyle.TotalsAmount);
                }
            }
            else
            {
                writer.WriteBlank(col, SaxStyle.TotalsBlank);
            }
        }

        writer.EndRow();
    }

    private static void WriteCancellationHeaders(SaxSheetWriter writer)
    {
        writer.BeginRow(1);
        for (var i = 0; i < CancellationHeaders.Length; i++)
        {
            writer.WriteText(i + 1, CancellationHeaders[i], SaxStyle.Bold);
        }

        writer.EndRow();
    }

    private static int WriteCancellationEntry(
        SaxSheetWriter writer,
        SaleCancellationAdjustmentEntry entry,
        int row,
        CancellationToken cancellationToken)
    {
        writer.BeginRow(row++);
        writer.WriteText(1, entry.ReferenceNumber, SaxStyle.Default);
        writer.WriteDate(2, entry.BusinessDate.ToDateTime(TimeOnly.MinValue), SaxStyle.Date);
        writer.WriteText(3, entry.InvoiceNumber, SaxStyle.Default);
        writer.WriteDate(4, entry.InvoiceBusinessDate.ToDateTime(TimeOnly.MinValue), SaxStyle.Date);
        writer.WriteText(5, entry.Seller.LegalName, SaxStyle.Default);
        writer.WriteText(6, entry.CustomerName, SaxStyle.Default);
        writer.WriteText(7, entry.Reason, SaxStyle.Default);
        writer.WriteNumber(8, -entry.RevenueAmount, SaxStyle.Amount);
        writer.WriteNumber(9, -entry.RecordedCogs, SaxStyle.Amount);
        writer.WriteNumber(10, entry.DueReductionAmount, SaxStyle.Amount);
        writer.WriteNumber(11, entry.CashRefundAmount, SaxStyle.Amount);
        writer.WriteText(16, entry.Disclaimer, SaxStyle.Default);
        writer.EndRow();

        foreach (var line in entry.Lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.BeginRow(row++);
            writer.WriteText(1, entry.ReferenceNumber, SaxStyle.Default);
            writer.WriteText(12, line.Description, SaxStyle.Default);
            writer.WriteNumber(13, line.Quantity, SaxStyle.Quantity);
            writer.WriteText(14, line.Uqc, SaxStyle.Default);
            writer.WriteNumber(15, line.RecordedCostAmount, SaxStyle.Amount);
            writer.EndRow();
        }

        return row;
    }

    private static void WritePeriodTotalInt(SaxSheetWriter writer, int row, string label, int value)
    {
        writer.BeginRow(row);
        writer.WriteText(1, label, SaxStyle.Default);
        writer.WriteInt(2, value, SaxStyle.Amount);
        writer.EndRow();
    }

    private static void WritePeriodTotalAmount(SaxSheetWriter writer, int row, string label, decimal value)
    {
        writer.BeginRow(row);
        writer.WriteText(1, label, SaxStyle.Default);
        writer.WriteNumber(2, value, SaxStyle.Amount);
        writer.EndRow();
    }
}
