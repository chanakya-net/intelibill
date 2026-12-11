using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Domain.Enums;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal static class SalesExcelSummarySaxRowWriter
{
    public static void WriteSummaryRow(
        SaxSheetWriter writer,
        SalesExportSummaryRowDto row,
        SummaryColumnPlan plan,
        int rowNumber,
        Dictionary<int, decimal> sums)
    {
        var textStyle = row.HasReturns ? SaxStyle.ReturnHighlightText : SaxStyle.Default;
        var dateStyle = row.HasReturns ? SaxStyle.ReturnHighlightDate : SaxStyle.Date;
        var amountStyle = row.HasReturns ? SaxStyle.ReturnHighlightAmount : SaxStyle.Amount;

        writer.BeginRow(rowNumber);
        writer.WriteText(plan.InvoiceNumberColumn, row.InvoiceNumber, textStyle);
        writer.WriteDate(plan.DateColumn, row.BusinessDate.ToDateTime(TimeOnly.MinValue), dateStyle);
        writer.WriteText(plan.CustomerColumn, row.CustomerName ?? string.Empty, textStyle);
        writer.WriteText(plan.PaymentMethodColumn, row.PaymentMethod, textStyle);
        WriteSummedAmount(writer, plan.PaidAmountColumn, row.PaidAmount, amountStyle, sums);
        WriteSummedAmount(writer, plan.DueAmountColumn, row.DueAmount, amountStyle, sums);
        writer.WriteText(plan.ReturnNumbersColumn, row.ReturnNumbers ?? string.Empty, textStyle);
        WriteSummedAmount(writer, plan.ReturnAmountColumn, row.ReturnAmount, amountStyle, sums);
        WriteSummedAmount(writer, plan.CreditNoteAppliedAmountColumn, row.CreditNoteAppliedAmount, amountStyle, sums);
        writer.WriteText(plan.IssuedCreditNoteCodesColumn, row.IssuedCreditNoteCodes ?? string.Empty, textStyle);
        WriteSummedAmount(writer, plan.IssuedCreditNoteAmountColumn, row.IssuedCreditNoteAmount, amountStyle, sums);
        WriteSummedAmount(writer, plan.SalesTaxableColumn, row.TaxableAmount, amountStyle, sums);

        WriteZeroRateCells(writer, plan, amountStyle);

        WriteSummedAmount(writer, plan.NetTaxableColumn, row.TaxableAmount - row.ReturnTaxableAmount, amountStyle, sums);
        WriteSummedAmount(writer, plan.NetSalesColumn, row.NetSalesAmount, amountStyle, sums);
        writer.WriteText(plan.StatusColumn, row.Status, textStyle);
        WriteTrailingSummaryColumns(writer, row, plan, textStyle, dateStyle);
        writer.EndRow();
    }

    public static bool WriteEarlierReturnsFromDataset(
        SaxSheetWriter writer,
        SalesExportDatasetDto dataset,
        SummaryColumnPlan plan,
        int rowNumber,
        Dictionary<int, decimal> sums)
    {
        var invoicesInPeriod = dataset.SummaryRows.Select(r => r.InvoiceNumber).ToHashSet(StringComparer.Ordinal);
        var earlier = dataset.ReturnAdjustments.Where(a => !invoicesInPeriod.Contains(a.InvoiceNumber)).ToList();
        if (earlier.Count == 0)
        {
            return false;
        }

        var labels = string.Join(", ", earlier.Select(a => a.Label));
        var returnAmount = earlier.Sum(a => a.FinancialAdjustment);
        var returnTaxable = earlier.Sum(a => a.TaxableAdjustment);
        var storeCredit = earlier.Sum(a => a.SettledBy(ReturnSettlementKind.StoreCreditIssued));
        WriteEarlierReturnsRow(writer, plan, rowNumber, labels, (returnAmount, returnTaxable, storeCredit), sums);
        return true;
    }

    public static bool WriteEarlierReturnsFromRollups(
        SaxSheetWriter writer,
        Dictionary<string, SalesReturnInvoiceRollup> returnRollups,
        SummaryColumnPlan plan,
        int rowNumber,
        Dictionary<int, decimal> sums)
    {
        var unmatched = returnRollups.Values.Where(r => !r.MatchedInPeriod).ToList();
        if (unmatched.Count == 0)
        {
            return false;
        }

        var labels = string.Join(", ", unmatched.SelectMany(r => r.Labels));
        var returnAmount = unmatched.Sum(r => r.ReturnAmount);
        var returnTaxable = unmatched.Sum(r => r.ReturnTaxableAmount);
        var storeCredit = unmatched.Sum(r => r.StoreCreditAmount);
        WriteEarlierReturnsRow(writer, plan, rowNumber, labels, (returnAmount, returnTaxable, storeCredit), sums);
        return true;
    }

    public static void WriteCancellationRow(
        SaxSheetWriter writer,
        SaleCancellationAdjustmentEntry entry,
        SummaryColumnPlan plan,
        int rowNumber,
        Dictionary<int, decimal> sums)
    {
        writer.BeginRow(rowNumber);
        writer.WriteText(plan.InvoiceNumberColumn, $"Cancellation {entry.ReferenceNumber}", SaxStyle.Default);
        writer.WriteDate(plan.DateColumn, entry.BusinessDate.ToDateTime(TimeOnly.MinValue), SaxStyle.Date);
        writer.WriteText(plan.CustomerColumn, entry.CustomerName, SaxStyle.Default);
        WriteSummedAmount(writer, plan.NetTaxableColumn, -entry.RevenueAmount, SaxStyle.Amount, sums);
        WriteSummedAmount(writer, plan.NetSalesColumn, -entry.TotalAmount, SaxStyle.Amount, sums);
        writer.WriteText(plan.StatusColumn, "Cancellation adjustment", SaxStyle.Default);
        writer.WriteText(plan.CancellationReferenceColumn, entry.InvoiceNumber, SaxStyle.Default);
        WriteSummedAmount(writer, plan.CancellationAmountColumn, entry.TotalAmount, SaxStyle.Amount, sums);
        writer.EndRow();
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public static void WriteTotalsRow(
        SaxSheetWriter writer,
        int dataRowCount,
        IReadOnlyList<SalesExportTaxBreakupDto> taxBreakup,
        SummaryColumnPlan plan,
        int firstDataRow,
        int totalsRow,
        Dictionary<int, decimal> sums)
#pragma warning restore IB1004
    {
        var lastDataRow = Math.Max(firstDataRow, totalsRow - 1);
        var hasData = dataRowCount > 0;
        var rateOverrides = BuildRateOverrideValues(taxBreakup, plan);
        var formulaColumns = plan.TotalFormulaColumns.ToHashSet();

        writer.BeginRow(totalsRow);
        for (var col = 1; col <= plan.TotalColumnsEnd; col++)
        {
            if (col == 1)
            {
                writer.WriteText(1, "TOTALS", SaxStyle.TotalsLabel);
            }
            else if (rateOverrides.TryGetValue(col, out var rateValue))
            {
                writer.WriteNumber(col, rateValue, SaxStyle.TotalsAmount);
            }
            else if (formulaColumns.Contains(col))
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

    private static void WriteZeroRateCells(SaxSheetWriter writer, SummaryColumnPlan plan, uint amountStyle)
    {
        foreach (var (rate, col) in plan.SalesTaxableRateColumns)
        {
            writer.WriteNumber(col, 0m, amountStyle);
            writer.WriteNumber(plan.SalesTaxRateColumns[rate], 0m, amountStyle);
        }

        foreach (var (rate, col) in plan.ReturnTaxableRateColumns)
        {
            writer.WriteNumber(col, 0m, amountStyle);
            writer.WriteNumber(plan.ReturnTaxRateColumns[rate], 0m, amountStyle);
        }
    }

    private static void WriteTrailingSummaryColumns(
        SaxSheetWriter writer,
        SalesExportSummaryRowDto row,
        SummaryColumnPlan plan,
        uint textStyle,
        uint dateStyle)
    {
        if (row.CancellationReference is not null)
        {
            writer.WriteText(plan.CancellationReferenceColumn, row.CancellationReference, textStyle);
        }
        else if (row.HasReturns)
        {
            writer.WriteBlank(plan.CancellationReferenceColumn, textStyle);
        }

        if (row.CancellationBusinessDate is { } cancelledOn)
        {
            writer.WriteDate(plan.CancellationDateColumn, cancelledOn.ToDateTime(TimeOnly.MinValue), dateStyle);
        }
        else if (row.HasReturns)
        {
            writer.WriteBlank(plan.CancellationDateColumn, textStyle);
        }

        if (row.HasReturns)
        {
            writer.WriteBlank(plan.CancellationAmountColumn, textStyle);
        }
    }

    private static void WriteEarlierReturnsRow(
        SaxSheetWriter writer,
        SummaryColumnPlan plan,
        int rowNumber,
        string labels,
        (decimal ReturnAmount, decimal ReturnTaxable, decimal StoreCredit) returns,
        Dictionary<int, decimal> sums)
    {
        var (returnAmount, returnTaxable, storeCredit) = returns;
        writer.BeginRow(rowNumber);
        for (var col = 1; col <= plan.TotalColumnsEnd; col++)
        {
            if (col == plan.InvoiceNumberColumn)
            {
                writer.WriteText(col, SalesExcelSummaryRenderer.EarlierSalesReturnsLabel, SaxStyle.EarlierReturnText);
            }
            else if (col == plan.ReturnNumbersColumn)
            {
                writer.WriteText(col, labels, SaxStyle.EarlierReturnText);
            }
            else if (col == plan.ReturnAmountColumn)
            {
                WriteSummedAmount(writer, col, returnAmount, SaxStyle.EarlierReturnAmount, sums);
            }
            else if (col == plan.IssuedCreditNoteAmountColumn)
            {
                WriteSummedAmount(writer, col, storeCredit, SaxStyle.EarlierReturnAmount, sums);
            }
            else if (col == plan.NetTaxableColumn)
            {
                WriteSummedAmount(writer, col, -returnTaxable, SaxStyle.EarlierReturnAmount, sums);
            }
            else if (col == plan.NetSalesColumn)
            {
                WriteSummedAmount(writer, col, -returnAmount, SaxStyle.EarlierReturnAmount, sums);
            }
            else
            {
                writer.WriteBlank(col, SaxStyle.EarlierReturnText);
            }
        }

        writer.EndRow();
    }

    private static Dictionary<int, decimal> BuildRateOverrideValues(
        IReadOnlyList<SalesExportTaxBreakupDto> taxBreakup,
        SummaryColumnPlan plan)
    {
        var breakupByRate = taxBreakup.ToDictionary(t => t.TaxRatePercent);
        var overrides = new Dictionary<int, decimal>();
        foreach (var (rate, col) in plan.SalesTaxableRateColumns)
        {
            overrides[col] = breakupByRate.GetValueOrDefault(rate)?.SaleTaxableAmount ?? 0m;
            overrides[plan.SalesTaxRateColumns[rate]] = breakupByRate.GetValueOrDefault(rate)?.SaleTaxAmount ?? 0m;
        }

        foreach (var (rate, col) in plan.ReturnTaxableRateColumns)
        {
            overrides[col] = breakupByRate.GetValueOrDefault(rate)?.ReturnTaxableAmount ?? 0m;
            overrides[plan.ReturnTaxRateColumns[rate]] = breakupByRate.GetValueOrDefault(rate)?.ReturnTaxAmount ?? 0m;
        }

        return overrides;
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

    private static void WriteSummedAmount(
        SaxSheetWriter writer,
        int col,
        decimal value,
        uint style,
        Dictionary<int, decimal> sums)
    {
        writer.WriteNumber(col, value, style);
        sums[col] = sums.GetValueOrDefault(col) + value;
    }
}
