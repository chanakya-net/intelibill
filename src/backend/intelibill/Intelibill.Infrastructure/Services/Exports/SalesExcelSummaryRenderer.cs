using ClosedXML.Excel;
using System.Globalization;

using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Domain.Enums;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class SalesExcelSummaryRenderer
{
    internal static void RenderSummary(XLWorkbook workbook, SalesExportDatasetDto dataset, CancellationToken cancellationToken = default)
    {
        var worksheet = workbook.Worksheets.Add("Sales Summary");

        var currentRow = 1;
        currentRow = SalesExcelExportRenderer.RenderMetadata(worksheet, dataset.Metadata, currentRow);

        currentRow++;

        var gstRates = dataset.TaxBreakup
            .Select(t => t.TaxRatePercent)
            .Distinct()
            .OrderBy(r => r)
            .ToList();

        var headerRow = currentRow + 1;
        var columnPlan = RenderHeaders(worksheet, gstRates, headerRow);
        var firstDataRow = headerRow + 1;

        var dataRow = firstDataRow;
        foreach (var row in dataset.SummaryRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RenderSummaryRow(worksheet, row, columnPlan, dataRow);
            dataRow++;
        }

        if (RenderEarlierSalesReturnsRow(worksheet, dataset, columnPlan, dataRow))
        {
            dataRow++;
        }

        foreach (var entry in dataset.CancellationAdjustments)
        {
            cancellationToken.ThrowIfCancellationRequested();
            worksheet.Cell(dataRow, columnPlan.InvoiceNumberColumn).Value = $"Cancellation {entry.ReferenceNumber}";
            worksheet.Cell(dataRow, columnPlan.DateColumn).Value = entry.BusinessDate.ToDateTime(TimeOnly.MinValue);
            worksheet.Cell(dataRow, columnPlan.DateColumn).Style.DateFormat.Format = "yyyy-MM-dd";
            worksheet.Cell(dataRow, columnPlan.CustomerColumn).Value = entry.CustomerName;
            worksheet.Cell(dataRow, columnPlan.StatusColumn).Value = "Cancellation adjustment";
            worksheet.Cell(dataRow, columnPlan.CancellationReferenceColumn).Value = entry.InvoiceNumber;
            SetAmount(worksheet, dataRow, columnPlan.CancellationAmountColumn, entry.TotalAmount);
            SetAmount(worksheet, dataRow, columnPlan.NetTaxableColumn, -entry.RevenueAmount);
            SetAmount(worksheet, dataRow, columnPlan.NetSalesColumn, -entry.TotalAmount);
            dataRow++;
        }

        var totalsRow = dataRow + 1;
        RenderTotalsRow(worksheet, dataRow - firstDataRow, dataset.TaxBreakup, columnPlan, firstDataRow, totalsRow);

        ApplyPolishing(worksheet, columnPlan.TotalColumnsEnd, headerRow);
    }

    internal const string EarlierSalesReturnsLabel = "Returns on earlier sales";

    /// <summary>
    /// Returns and voids posted in the period against sales made before it have no invoice row here.
    /// One row carries them so the sheet's return totals equal the Return Adjustments sheet.
    /// </summary>
    internal static bool RenderEarlierSalesReturnsRow(
        IXLWorksheet worksheet,
        SalesExportDatasetDto dataset,
        SummaryColumnPlan columnPlan,
        int rowNum)
    {
        var invoicesInPeriod = dataset.SummaryRows.Select(r => r.InvoiceNumber).ToHashSet(StringComparer.Ordinal);
        var earlier = dataset.ReturnAdjustments
            .Where(a => !invoicesInPeriod.Contains(a.InvoiceNumber))
            .ToList();
        if (earlier.Count == 0)
        {
            return false;
        }

        var returnAmount = earlier.Sum(a => a.FinancialAdjustment);
        var returnTaxable = earlier.Sum(a => a.TaxableAdjustment);
        var storeCredit = earlier.Sum(a => a.SettledBy(ReturnSettlementKind.StoreCreditIssued));

        worksheet.Cell(rowNum, columnPlan.InvoiceNumberColumn).Value = EarlierSalesReturnsLabel;
        worksheet.Cell(rowNum, columnPlan.ReturnNumbersColumn).Value = string.Join(", ", earlier.Select(a => a.Label));
        SetAmount(worksheet, rowNum, columnPlan.ReturnAmountColumn, returnAmount);
        SetAmount(worksheet, rowNum, columnPlan.IssuedCreditNoteAmountColumn, storeCredit);
        SetAmount(worksheet, rowNum, columnPlan.NetTaxableColumn, -returnTaxable);
        SetAmount(worksheet, rowNum, columnPlan.NetSalesColumn, -returnAmount);
        worksheet.Range(rowNum, 1, rowNum, columnPlan.TotalColumnsEnd).Style.Fill.BackgroundColor = XLColor.FromHtml("#FFF8E1");
        worksheet.Range(rowNum, 1, rowNum, columnPlan.TotalColumnsEnd).Style.Font.Italic = true;
        return true;
    }

    private static void SetAmount(IXLWorksheet worksheet, int row, int column, decimal value)
    {
        worksheet.Cell(row, column).Value = value;
        worksheet.Cell(row, column).Style.NumberFormat.Format = "#,##0.00";
    }

    internal static SummaryColumnPlan RenderHeaders(IXLWorksheet worksheet, IReadOnlyList<decimal> gstRates, int startRow)
    {
        var col = 1;
        var plan = new SummaryColumnPlan();

        RenderInvoiceAndSettlementHeaders(worksheet, startRow, plan, ref col);

        foreach (var rate in gstRates)
        {
            var rateLabel = FormatRate(rate);

            worksheet.Cell(startRow, col).Value = $"Sales Taxable {rateLabel}%";
            plan.SalesTaxableRateColumns[rate] = col;
            plan.TotalFormulaColumns.Add(col++);

            worksheet.Cell(startRow, col).Value = $"Sales GST {rateLabel}%";
            plan.SalesTaxRateColumns[rate] = col;
            plan.TotalFormulaColumns.Add(col++);
        }

        foreach (var rate in gstRates)
        {
            var rateLabel = FormatRate(rate);

            worksheet.Cell(startRow, col).Value = $"Return Taxable {rateLabel}%";
            plan.ReturnTaxableRateColumns[rate] = col;
            plan.TotalFormulaColumns.Add(col++);

            worksheet.Cell(startRow, col).Value = $"Return GST {rateLabel}%";
            plan.ReturnTaxRateColumns[rate] = col;
            plan.TotalFormulaColumns.Add(col++);
        }

        worksheet.Cell(startRow, col).Value = "Net Taxable";
        plan.NetTaxableColumn = col;
        plan.TotalFormulaColumns.Add(col++);

        worksheet.Cell(startRow, col).Value = "Net Sales Amount";
        plan.NetSalesColumn = col;
        plan.TotalFormulaColumns.Add(col++);

        worksheet.Cell(startRow, col).Value = "Status";
        plan.StatusColumn = col++;
        worksheet.Cell(startRow, col).Value = "Cancellation / original invoice";
        plan.CancellationReferenceColumn = col++;
        worksheet.Cell(startRow, col).Value = "Cancellation date";
        plan.CancellationDateColumn = col++;
        worksheet.Cell(startRow, col).Value = "Cancellation amount";
        plan.CancellationAmountColumn = col;
        plan.TotalFormulaColumns.Add(col++);

        for (var i = 1; i < col; i++)
        {
            worksheet.Cell(startRow, i).Style.Font.Bold = true;
            worksheet.Cell(startRow, i).Style.Font.FontColor = XLColor.White;
            worksheet.Cell(startRow, i).Style.Fill.BackgroundColor = XLColor.FromHtml("#2D4A87");
            worksheet.Cell(startRow, i).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        plan.HeaderRow = startRow;
        plan.TotalColumnsEnd = col - 1;
        return plan;
    }

    private static void RenderInvoiceAndSettlementHeaders(IXLWorksheet worksheet, int startRow, SummaryColumnPlan plan, ref int col)
    {
        worksheet.Cell(startRow, col).Value = "Invoice #";
        plan.InvoiceNumberColumn = col++;

        worksheet.Cell(startRow, col).Value = "Date";
        plan.DateColumn = col++;

        worksheet.Cell(startRow, col).Value = "Customer";
        plan.CustomerColumn = col++;

        worksheet.Cell(startRow, col).Value = "Payment Method";
        plan.PaymentMethodColumn = col++;

        worksheet.Cell(startRow, col).Value = "Paid Amount";
        plan.PaidAmountColumn = col;
        plan.TotalFormulaColumns.Add(col++);

        worksheet.Cell(startRow, col).Value = "Due Amount";
        plan.DueAmountColumn = col;
        plan.TotalFormulaColumns.Add(col++);

        worksheet.Cell(startRow, col).Value = "Return #";
        plan.ReturnNumbersColumn = col++;

        worksheet.Cell(startRow, col).Value = "Return Amount";
        plan.ReturnAmountColumn = col;
        plan.TotalFormulaColumns.Add(col++);

        worksheet.Cell(startRow, col).Value = "Credit Note Applied";
        plan.CreditNoteAppliedAmountColumn = col;
        plan.TotalFormulaColumns.Add(col++);

        worksheet.Cell(startRow, col).Value = "Credit Note Issued";
        plan.IssuedCreditNoteCodesColumn = col++;

        worksheet.Cell(startRow, col).Value = "Credit Note Issued Amount";
        plan.IssuedCreditNoteAmountColumn = col;
        plan.TotalFormulaColumns.Add(col++);

        worksheet.Cell(startRow, col).Value = "Sales Taxable";
        plan.SalesTaxableColumn = col;
        plan.TotalFormulaColumns.Add(col++);
    }

    internal static void RenderSummaryRow(
        IXLWorksheet worksheet,
        SalesExportSummaryRowDto row,
        SummaryColumnPlan columnPlan,
        int rowNum)
    {
        worksheet.Cell(rowNum, columnPlan.InvoiceNumberColumn).Value = row.InvoiceNumber;
        worksheet.Cell(rowNum, columnPlan.DateColumn).Value = row.BusinessDate.ToDateTime(TimeOnly.MinValue);
        worksheet.Cell(rowNum, columnPlan.DateColumn).Style.DateFormat.Format = "yyyy-MM-dd";
        worksheet.Cell(rowNum, columnPlan.CustomerColumn).Value = row.CustomerName ?? string.Empty;
        worksheet.Cell(rowNum, columnPlan.PaymentMethodColumn).Value = row.PaymentMethod;

        worksheet.Cell(rowNum, columnPlan.PaidAmountColumn).Value = row.PaidAmount;
        worksheet.Cell(rowNum, columnPlan.PaidAmountColumn).Style.NumberFormat.Format = "#,##0.00";

        worksheet.Cell(rowNum, columnPlan.DueAmountColumn).Value = row.DueAmount;
        worksheet.Cell(rowNum, columnPlan.DueAmountColumn).Style.NumberFormat.Format = "#,##0.00";

        worksheet.Cell(rowNum, columnPlan.ReturnNumbersColumn).Value = row.ReturnNumbers ?? string.Empty;

        worksheet.Cell(rowNum, columnPlan.ReturnAmountColumn).Value = row.ReturnAmount;
        worksheet.Cell(rowNum, columnPlan.ReturnAmountColumn).Style.NumberFormat.Format = "#,##0.00";

        worksheet.Cell(rowNum, columnPlan.CreditNoteAppliedAmountColumn).Value = row.CreditNoteAppliedAmount;
        worksheet.Cell(rowNum, columnPlan.CreditNoteAppliedAmountColumn).Style.NumberFormat.Format = "#,##0.00";

        worksheet.Cell(rowNum, columnPlan.IssuedCreditNoteCodesColumn).Value = row.IssuedCreditNoteCodes ?? string.Empty;

        worksheet.Cell(rowNum, columnPlan.IssuedCreditNoteAmountColumn).Value = row.IssuedCreditNoteAmount;
        worksheet.Cell(rowNum, columnPlan.IssuedCreditNoteAmountColumn).Style.NumberFormat.Format = "#,##0.00";

        worksheet.Cell(rowNum, columnPlan.SalesTaxableColumn).Value = row.TaxableAmount;
        worksheet.Cell(rowNum, columnPlan.SalesTaxableColumn).Style.NumberFormat.Format = "#,##0.00";

        foreach (var (_, salesTaxableColumn) in columnPlan.SalesTaxableRateColumns)
        {
            worksheet.Cell(rowNum, salesTaxableColumn).Value = 0m;
            worksheet.Cell(rowNum, salesTaxableColumn).Style.NumberFormat.Format = "#,##0.00";
        }

        foreach (var (_, salesTaxColumn) in columnPlan.SalesTaxRateColumns)
        {
            worksheet.Cell(rowNum, salesTaxColumn).Value = 0m;
            worksheet.Cell(rowNum, salesTaxColumn).Style.NumberFormat.Format = "#,##0.00";
        }

        foreach (var (_, returnTaxableColumn) in columnPlan.ReturnTaxableRateColumns)
        {
            worksheet.Cell(rowNum, returnTaxableColumn).Value = 0m;
            worksheet.Cell(rowNum, returnTaxableColumn).Style.NumberFormat.Format = "#,##0.00";
        }

        foreach (var (_, returnTaxColumn) in columnPlan.ReturnTaxRateColumns)
        {
            worksheet.Cell(rowNum, returnTaxColumn).Value = 0m;
            worksheet.Cell(rowNum, returnTaxColumn).Style.NumberFormat.Format = "#,##0.00";
        }

        worksheet.Cell(rowNum, columnPlan.NetTaxableColumn).Value = row.TaxableAmount - row.ReturnTaxableAmount;
        worksheet.Cell(rowNum, columnPlan.NetTaxableColumn).Style.NumberFormat.Format = "#,##0.00";

        worksheet.Cell(rowNum, columnPlan.NetSalesColumn).Value = row.NetSalesAmount;
        worksheet.Cell(rowNum, columnPlan.NetSalesColumn).Style.NumberFormat.Format = "#,##0.00";

        worksheet.Cell(rowNum, columnPlan.StatusColumn).Value = row.Status;
        worksheet.Cell(rowNum, columnPlan.CancellationReferenceColumn).Value = row.CancellationReference;
        if (row.CancellationBusinessDate is { } cancelledOn)
        {
            worksheet.Cell(rowNum, columnPlan.CancellationDateColumn).Value = cancelledOn.ToDateTime(TimeOnly.MinValue);
            worksheet.Cell(rowNum, columnPlan.CancellationDateColumn).Style.DateFormat.Format = "yyyy-MM-dd";
        }

        if (row.HasReturns)
        {
            worksheet.Range(rowNum, 1, rowNum, columnPlan.TotalColumnsEnd).Style.Fill.BackgroundColor = XLColor.FromHtml("#FFF8E1");
        }
    }

    internal static void RenderTotalsRow(
        IXLWorksheet worksheet,
        int dataRowCount,
        IReadOnlyList<SalesExportTaxBreakupDto> taxBreakup,
        SummaryColumnPlan columnPlan,
        int firstDataRow,
        int totalsRow)
    {
        var lastDataRow = Math.Max(firstDataRow, totalsRow - 1);
        var hasData = dataRowCount > 0;
        var breakupByRate = taxBreakup.ToDictionary(t => t.TaxRatePercent);

        worksheet.Cell(totalsRow, 1).Value = "TOTALS";
        worksheet.Cell(totalsRow, 1).Style.Font.Bold = true;

        foreach (var col in columnPlan.TotalFormulaColumns)
        {
            if (hasData)
            {
                var columnLetter = XLHelper.GetColumnLetterFromNumber(col);
                worksheet.Cell(totalsRow, col).FormulaA1 = $"SUM({columnLetter}{firstDataRow}:{columnLetter}{lastDataRow})";
            }
            else
            {
                worksheet.Cell(totalsRow, col).Value = 0m;
            }

            worksheet.Cell(totalsRow, col).Style.NumberFormat.Format = "#,##0.00";
            worksheet.Cell(totalsRow, col).Style.Font.Bold = true;
        }

        foreach (var (rate, salesTaxableColumn) in columnPlan.SalesTaxableRateColumns)
        {
            var saleTaxable = breakupByRate.GetValueOrDefault(rate)?.SaleTaxableAmount ?? 0m;
            worksheet.Cell(totalsRow, salesTaxableColumn).Value = saleTaxable;

            var saleTax = breakupByRate.GetValueOrDefault(rate)?.SaleTaxAmount ?? 0m;
            var salesTaxCol = columnPlan.SalesTaxRateColumns[rate];
            worksheet.Cell(totalsRow, salesTaxCol).Value = saleTax;
        }

        foreach (var (rate, returnTaxableColumn) in columnPlan.ReturnTaxableRateColumns)
        {
            var returnTaxable = breakupByRate.GetValueOrDefault(rate)?.ReturnTaxableAmount ?? 0m;
            worksheet.Cell(totalsRow, returnTaxableColumn).Value = returnTaxable;

            var returnTaxCol = columnPlan.ReturnTaxRateColumns[rate];
            var returnTax = breakupByRate.GetValueOrDefault(rate)?.ReturnTaxAmount ?? 0m;
            worksheet.Cell(totalsRow, returnTaxCol).Value = returnTax;
        }

        var range = worksheet.Range(totalsRow, 1, totalsRow, columnPlan.TotalColumnsEnd);
        range.Style.Fill.BackgroundColor = XLColor.FromHtml("#EAF3FF");
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Thick;
    }

    internal static void ApplyPolishing(IXLWorksheet worksheet, int totalColumnsEnd, int headerRow)
    {
        worksheet.SheetView.FreezeRows(headerRow);
        worksheet.Range(headerRow, 1, headerRow, totalColumnsEnd).SetAutoFilter();
        worksheet.Columns(1, totalColumnsEnd).AdjustToContents();

        for (var col = 1; col <= totalColumnsEnd; col++)
        {
            if (worksheet.Column(col).Width < 12)
            {
                worksheet.Column(col).Width = 12;
            }
        }

        worksheet.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
    }

    internal static string FormatRate(decimal rate)
    {
        return rate.ToString("0.##", CultureInfo.InvariantCulture);
    }
}

internal sealed class SummaryColumnPlan
{
    public SummaryColumnPlan()
    {
        SalesTaxableRateColumns = [];
        SalesTaxRateColumns = [];
        ReturnTaxableRateColumns = [];
        ReturnTaxRateColumns = [];
        TotalFormulaColumns = [];
    }

    public int StatusColumn { get; set; }
    public int CancellationReferenceColumn { get; set; }
    public int CancellationDateColumn { get; set; }
    public int CancellationAmountColumn { get; set; }
    public int HeaderRow { get; set; }
    public int InvoiceNumberColumn { get; set; }
    public int DateColumn { get; set; }
    public int CustomerColumn { get; set; }
    public int PaymentMethodColumn { get; set; }
    public int PaidAmountColumn { get; set; }
    public int DueAmountColumn { get; set; }
    public int ReturnNumbersColumn { get; set; }
    public int ReturnAmountColumn { get; set; }
    public int CreditNoteAppliedAmountColumn { get; set; }
    public int IssuedCreditNoteCodesColumn { get; set; }
    public int IssuedCreditNoteAmountColumn { get; set; }
    public int SalesTaxableColumn { get; set; }
    public Dictionary<decimal, int> SalesTaxableRateColumns { get; }
    public Dictionary<decimal, int> SalesTaxRateColumns { get; }
    public Dictionary<decimal, int> ReturnTaxableRateColumns { get; }
    public Dictionary<decimal, int> ReturnTaxRateColumns { get; }
    public int NetTaxableColumn { get; set; }
    public int NetSalesColumn { get; set; }
    public int TotalColumnsEnd { get; set; }
    public List<int> TotalFormulaColumns { get; }
}
