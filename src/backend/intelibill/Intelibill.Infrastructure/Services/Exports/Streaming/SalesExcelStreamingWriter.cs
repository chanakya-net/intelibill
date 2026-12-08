using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Sales.Services;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal static class SalesExcelStreamingWriter
{
    private const int StreamingPageSize = 500;

    public static void WriteDataset(
        SalesExportDatasetDto dataset,
        Stream destination,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(destination);
        cancellationToken.ThrowIfCancellationRequested();

        var isLineItems = string.Equals(
            dataset.Metadata.ExportLevel,
            SalesExportLevel.LineItems,
            StringComparison.OrdinalIgnoreCase);

        using var workbook = new SaxWorkbookWriter(destination);
        if (isLineItems)
        {
            workbook.WriteSheet(
                SalesExcelLineItemSaxWriter.SheetName,
                SalesSaxMetadataWriter.HeaderRowNumber,
                SaxWorkbookWriter.UniformWidths(SalesExcelLineItemSaxWriter.ColumnCount),
                sheet => SalesExcelLineItemSaxWriter.WriteFromDataset(sheet, dataset, cancellationToken));
        }
        else
        {
            var gstRates = dataset.TaxBreakup.Select(t => t.TaxRatePercent).Distinct().OrderBy(r => r).ToList();
            var plan = SalesExcelSummarySaxWriter.BuildColumnPlan(gstRates, SalesSaxMetadataWriter.HeaderRowNumber);
            workbook.WriteSheet(
                SalesExcelSummarySaxWriter.SheetName,
                SalesSaxMetadataWriter.HeaderRowNumber,
                SaxWorkbookWriter.UniformWidths(plan.TotalColumnsEnd),
                sheet => SalesExcelSummarySaxWriter.WriteFromDataset(sheet, dataset, gstRates, plan, cancellationToken));
        }

        workbook.WriteSheet(
            SalesExcelAuxiliarySaxWriter.ReturnAdjustmentsSheetName,
            SalesSaxMetadataWriter.HeaderRowNumber,
            SaxWorkbookWriter.UniformWidths(SalesExcelAuxiliarySaxWriter.ReturnAdjustmentsColumnCount),
            sheet => SalesExcelAuxiliarySaxWriter.WriteReturnAdjustmentsFromDataset(sheet, dataset, cancellationToken));

        if (dataset.CancellationAdjustments.Count > 0)
        {
            WriteDatasetCancellationsAndTotals(workbook, dataset, cancellationToken);
        }
    }

    public static async Task<ErrorOr<Success>> WriteFromSnapshotWithLimitsAsync(
        SalesExportMetadataDto metadata,
        IExportReadSnapshot snapshot,
        Guid shopId,
        ExportWindow window,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var counts = await snapshot.CountAsync(
            shopId,
            window,
            metadata.ExportLevel,
            SalesExportFormat.Xlsx,
            cancellationToken);

        if (counts.OutputRows > ExportReadLimits.FileRows)
        {
            return Errors.Export.RowLimitExceeded(
                ExportReadLimits.FileRows,
                counts.OutputRows,
                metadata.ExportLevel,
                SalesExportFormat.Xlsx);
        }

        if (counts.SourceRows > ExportReadLimits.SourceRows)
        {
            return Errors.Export.ReadLimitExceeded(
                ExportReadLimits.SourceRows,
                counts.SourceRows,
                metadata.ExportLevel,
                SalesExportFormat.Xlsx);
        }

        await WriteFromSnapshotAsync(metadata, snapshot, shopId, window, destination, cancellationToken);
        return Result.Success;
    }

    public static async Task WriteFromSnapshotAsync(
        SalesExportMetadataDto metadata,
        IExportReadSnapshot snapshot,
        Guid shopId,
        ExportWindow window,
        Stream destination,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(destination);
        cancellationToken.ThrowIfCancellationRequested();

        var isLineItems = string.Equals(
            metadata.ExportLevel,
            SalesExportLevel.LineItems,
            StringComparison.OrdinalIgnoreCase);

        using var workbook = new SaxWorkbookWriter(destination);
        if (isLineItems)
        {
            await StreamLineItemsWorkbookAsync(workbook, metadata, snapshot, shopId, window, cancellationToken);
        }
        else
        {
            await StreamSummaryWorkbookAsync(workbook, metadata, snapshot, shopId, window, cancellationToken);
        }
    }

    private static async Task StreamLineItemsWorkbookAsync(
        SaxWorkbookWriter workbook,
        SalesExportMetadataDto metadata,
        IExportReadSnapshot snapshot,
        Guid shopId,
        ExportWindow window,
        CancellationToken cancellationToken)
    {
        var totals = new SalesPeriodTotals();
        await workbook.WriteSheetAsync(
            SalesExcelLineItemSaxWriter.SheetName,
            SalesSaxMetadataWriter.HeaderRowNumber,
            SaxWorkbookWriter.UniformWidths(SalesExcelLineItemSaxWriter.ColumnCount),
            sheet => SalesExcelLineItemSaxWriter.WriteFromSnapshotAsync(
                sheet, metadata, snapshot, shopId, window, totals, cancellationToken),
            displayOrder: 0);

        await workbook.WriteSheetAsync(
            SalesExcelAuxiliarySaxWriter.ReturnAdjustmentsSheetName,
            SalesSaxMetadataWriter.HeaderRowNumber,
            SaxWorkbookWriter.UniformWidths(SalesExcelAuxiliarySaxWriter.ReturnAdjustmentsColumnCount),
            sheet => SalesExcelAuxiliarySaxWriter.WriteReturnAdjustmentsFromSnapshotAsync(
                sheet, metadata, snapshot, shopId, window, rollupsByInvoice: null, totals, cancellationToken),
            displayOrder: 1);

        var firstCancelPage = await snapshot.ReadPageAsync(
            shopId,
            window,
            metadata.ExportLevel,
            new ExportCursor(ExportSource.Cancellations),
            StreamingPageSize,
            cancellationToken);

        if (firstCancelPage.CancellationAdjustments.Count == 0)
        {
            return;
        }

        await workbook.WriteSheetAsync(
            SalesExcelAuxiliarySaxWriter.CancellationsSheetName,
            freezeRows: 1,
            SaxWorkbookWriter.UniformWidths(SalesExcelAuxiliarySaxWriter.CancellationsColumnCount),
            sheet => SalesExcelAuxiliarySaxWriter.WriteCancellationsFromSnapshotAsync(
                sheet, snapshot, shopId, window, metadata.ExportLevel, firstCancelPage, totals, cancellationToken),
            displayOrder: 2);

        workbook.WriteSheet(
            SalesExcelAuxiliarySaxWriter.PeriodTotalsSheetName,
            freezeRows: 0,
            [28, 18],
            sheet => SalesExcelAuxiliarySaxWriter.WritePeriodTotals(sheet, totals),
            displayOrder: 3);
    }

    private static async Task StreamSummaryWorkbookAsync(
        SaxWorkbookWriter workbook,
        SalesExportMetadataDto metadata,
        IExportReadSnapshot snapshot,
        Guid shopId,
        ExportWindow window,
        CancellationToken cancellationToken)
    {
        var distinctRates = await snapshot.ReadDistinctTaxRatesAsync(shopId, window, cancellationToken);
        var totals = new SalesPeriodTotals();
        var rollupsByInvoice = new Dictionary<string, SalesReturnInvoiceRollup>(StringComparer.Ordinal);

        // Stream Return Adjustments first so per-invoice return rollups are ready before streaming Sales Summary,
        // while displayOrder preserves the exact [Sales Summary, Return Adjustments, ...] tab sequence.
        await workbook.WriteSheetAsync(
            SalesExcelAuxiliarySaxWriter.ReturnAdjustmentsSheetName,
            SalesSaxMetadataWriter.HeaderRowNumber,
            SaxWorkbookWriter.UniformWidths(SalesExcelAuxiliarySaxWriter.ReturnAdjustmentsColumnCount),
            sheet => SalesExcelAuxiliarySaxWriter.WriteReturnAdjustmentsFromSnapshotAsync(
                sheet, metadata, snapshot, shopId, window, rollupsByInvoice, totals, cancellationToken),
            displayOrder: 1);

        var rateSet = new SortedSet<decimal>(distinctRates);
        foreach (var rate in totals.TaxByRate.Keys)
        {
            rateSet.Add(rate);
        }

        var gstRates = rateSet.ToList();
        var plan = SalesExcelSummarySaxWriter.BuildColumnPlan(gstRates, SalesSaxMetadataWriter.HeaderRowNumber);

        await workbook.WriteSheetAsync(
            SalesExcelSummarySaxWriter.SheetName,
            SalesSaxMetadataWriter.HeaderRowNumber,
            SaxWorkbookWriter.UniformWidths(plan.TotalColumnsEnd),
            sheet => SalesExcelSummarySaxWriter.WriteFromSnapshotAsync(
                sheet, metadata, snapshot, shopId, window, gstRates, plan, rollupsByInvoice, totals, cancellationToken),
            displayOrder: 0);

        if (totals.CancellationCount == 0)
        {
            return;
        }

        await workbook.WriteSheetAsync(
            SalesExcelAuxiliarySaxWriter.CancellationsSheetName,
            freezeRows: 1,
            SaxWorkbookWriter.UniformWidths(SalesExcelAuxiliarySaxWriter.CancellationsColumnCount),
            sheet => SalesExcelAuxiliarySaxWriter.WriteCancellationsFromSnapshotAsync(
                sheet, snapshot, shopId, window, metadata.ExportLevel, firstPage: null, totalsToAccumulate: null, cancellationToken),
            displayOrder: 2);

        workbook.WriteSheet(
            SalesExcelAuxiliarySaxWriter.PeriodTotalsSheetName,
            freezeRows: 0,
            [28, 18],
            sheet => SalesExcelAuxiliarySaxWriter.WritePeriodTotals(sheet, totals),
            displayOrder: 3);
    }

    private static void WriteDatasetCancellationsAndTotals(
        SaxWorkbookWriter workbook,
        SalesExportDatasetDto dataset,
        CancellationToken cancellationToken)
    {
        workbook.WriteSheet(
            SalesExcelAuxiliarySaxWriter.CancellationsSheetName,
            freezeRows: 1,
            SaxWorkbookWriter.UniformWidths(SalesExcelAuxiliarySaxWriter.CancellationsColumnCount),
            sheet => SalesExcelAuxiliarySaxWriter.WriteCancellationsFromList(sheet, dataset.CancellationAdjustments, cancellationToken));

        var totals = new SalesPeriodTotals
        {
            OriginalInvoiceCount = dataset.SummaryRows.Count,
            IssuedSalesTotal = dataset.SummaryRows.Sum(r => r.TotalAmount),
            ReturnFinancialTotal = dataset.ReturnAdjustments.Sum(r => r.FinancialAdjustment),
            CancellationCount = dataset.CancellationAdjustments.Count,
            CancellationTotal = dataset.CancellationAdjustments.Sum(c => c.TotalAmount),
        };
        totals.AddTaxBreakup(dataset.TaxBreakup);

        workbook.WriteSheet(
            SalesExcelAuxiliarySaxWriter.PeriodTotalsSheetName,
            freezeRows: 0,
            [28, 18],
            sheet => SalesExcelAuxiliarySaxWriter.WritePeriodTotals(sheet, totals));
    }
}
