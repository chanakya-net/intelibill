using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Services.Exports;
using Intelibill.Infrastructure.Services.Exports.Streaming;
using NSubstitute;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Exports;

public sealed class SalesExcelStreamingTests
{
    private static SalesExcelExportRenderer CreateSut() => new();

    [Fact]
    public async Task WriteToStreamAsync_DatasetSummary_MatchesExpectedSheetsHeadersFormulasAndTotals()
    {
        var metadata = CreateMetadata(SalesExportLevel.Summary);
        var summaryRows = new List<SalesExportSummaryRowDto>
        {
            new(
                "INV-001",
                new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero),
                new DateOnly(2026, 5, 1),
                "Alice",
                "Cash",
                1000m,
                200m,
                1000m,
                0m,
                1000m,
                50m,
                1050m,
                null,
                0m,
                0m,
                0m,
                1050m,
                false,
                2),
            new(
                "INV-002",
                new DateTimeOffset(2026, 5, 2, 11, 0, 0, TimeSpan.Zero),
                new DateOnly(2026, 5, 2),
                "Bob",
                "UPI",
                500m,
                0m,
                500m,
                0m,
                500m,
                90m,
                590m,
                "RET-2",
                118m,
                100m,
                18m,
                472m,
                true,
                1,
                50m,
                "CN-001",
                118m),
        };
        var inPeriodReturn = CreateAdjustment("RET-2", "INV-002", 118m, 100m, 18m,
            new ReturnAdjustmentSettlement(ReturnSettlementKind.StoreCreditIssued, 118m, null, Guid.NewGuid(), "CN-001"));
        var earlierReturn = CreateAdjustment("RET-1", "INV-OLD", 59m, 50m, 9m,
            new ReturnAdjustmentSettlement(ReturnSettlementKind.ExternalRefund, 59m, null, null, null));
        var cancellation = CreateCancellation();
        var taxBreakup = new List<SalesExportTaxBreakupDto>
        {
            new(0m, 0m, 0m, 0m, 0m) { CancellationTaxableAmount = 200m },
            new(5m, 1000m, 50m, 0m, 0m),
            new(18m, 500m, 90m, 150m, 27m),
        };

        var dataset = new SalesExportDatasetDto(
            metadata,
            summaryRows,
            [],
            taxBreakup,
            [inPeriodReturn, earlierReturn])
        {
            CancellationAdjustments = [cancellation],
        };

        using var stream = new MemoryStream();
        await CreateSut().WriteToStreamAsync(dataset, stream, CancellationToken.None);

        AssertValidOpenXml(stream);

        AssertSummaryStream(stream);
    }

    private static void AssertSummaryStream(MemoryStream stream)
    {
        stream.Position = 0;
        using var workbook = new XLWorkbook(stream);
        Assert.Equal(
            ["Sales Summary", "Return Adjustments", "Sale Cancellations", "Period Totals"],
            workbook.Worksheets.Select(w => w.Name).ToArray());

        var summary = workbook.Worksheet("Sales Summary");
        var headerRow = FindRow(summary, "Invoice #");
        var earlierRow = FindRow(summary, "Returns on earlier sales");
        var cancelRow = FindRow(summary, "Cancellation SC-001");
        var totalsRow = FindRow(summary, "TOTALS");

        Assert.Equal("Green Mart", summary.Cell(FindRow(summary, "Shop:"), 2).GetString());
        Assert.Equal("INV-001", summary.Cell(headerRow + 1, 1).GetString());
        Assert.Equal("INV-002", summary.Cell(headerRow + 2, 1).GetString());
        Assert.Equal(headerRow + 3, earlierRow);
        Assert.Equal(headerRow + 4, cancelRow);

        var paidCol = FindColumn(summary, headerRow, "Paid Amount");
        var returnAmtCol = FindColumn(summary, headerRow, "Return Amount");
        var netSalesCol = FindColumn(summary, headerRow, "Net Sales Amount");
        Assert.True(summary.Cell(totalsRow, paidCol).HasFormula);
        Assert.Equal(1500m, summary.Cell(totalsRow, paidCol).GetValue<decimal>());
        Assert.Equal(177m, summary.Cell(totalsRow, returnAmtCol).GetValue<decimal>());
        Assert.Equal(1263m, summary.Cell(totalsRow, netSalesCol).GetValue<decimal>());
        Assert.Equal(1000m, summary.Cell(totalsRow, FindColumn(summary, headerRow, "Sales Taxable 5%")).GetValue<decimal>());
        Assert.Equal(50m, summary.Cell(totalsRow, FindColumn(summary, headerRow, "Sales GST 5%")).GetValue<decimal>());
        Assert.Equal(150m, summary.Cell(totalsRow, FindColumn(summary, headerRow, "Return Taxable 18%")).GetValue<decimal>());
        Assert.Equal(27m, summary.Cell(totalsRow, FindColumn(summary, headerRow, "Return GST 18%")).GetValue<decimal>());

        var returnsSheet = workbook.Worksheet("Return Adjustments");
        var retTotals = FindRow(returnsSheet, "TOTALS");
        Assert.Equal(177m, returnsSheet.Cell(retTotals, 7).GetValue<decimal>());

        var cancellationsSheet = workbook.Worksheet("Sale Cancellations");
        Assert.Equal("SC-001", cancellationsSheet.Cell(2, 1).GetString());
        Assert.Equal(-200m, cancellationsSheet.Cell(2, 8).GetValue<decimal>());

        var periodTotals = workbook.Worksheet("Period Totals");
        Assert.Equal(2m, periodTotals.Cell(1, 2).GetValue<decimal>());
        Assert.Equal(1640m, periodTotals.Cell(2, 2).GetValue<decimal>());
        Assert.Equal(177m, periodTotals.Cell(3, 2).GetValue<decimal>());
        Assert.Equal(200m, periodTotals.Cell(4, 2).GetValue<decimal>());
        Assert.Equal(1263m, periodTotals.Cell(5, 2).GetValue<decimal>());
    }

    [Fact]
    public async Task WriteToStreamAsync_DatasetLineItems_WritesAllColumnsAndOmitsEmptyCancellations()
    {
        var metadata = CreateMetadata(SalesExportLevel.LineItems);
        var lines = new List<SalesExportLineItemRowDto>
        {
            new(
                "INV-001",
                new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero),
                new DateOnly(2026, 5, 1),
                "Alice",
                "Tomato",
                10m,
                50m,
                5m,
                2m,
                5m,
                500m,
                25m,
                518m,
                false,
                2m,
                "Partial",
                "RET-001"),
        };
        var dataset = new SalesExportDatasetDto(metadata, [], lines, [new(5m, 500m, 25m, 0m, 0m)], []);

        using var stream = new MemoryStream();
        await CreateSut().WriteToStreamAsync(dataset, stream, CancellationToken.None);

        AssertValidOpenXml(stream);

        stream.Position = 0;
        using var workbook = new XLWorkbook(stream);
        Assert.Equal(["Sales Line Items", "Return Adjustments"], workbook.Worksheets.Select(w => w.Name).ToArray());

        var sheet = workbook.Worksheet("Sales Line Items");
        var headerRow = FindRow(sheet, "Invoice #");
        var totalsRow = FindRow(sheet, "TOTALS");

        Assert.Equal("Tomato", sheet.Cell(headerRow + 1, 4).GetString());
        Assert.Equal("No", sheet.Cell(headerRow + 1, 13).GetString());
        Assert.True(sheet.Cell(totalsRow, 5).HasFormula);
        Assert.Equal(10m, sheet.Cell(totalsRow, 5).GetValue<decimal>());
        Assert.Equal(518m, sheet.Cell(totalsRow, 12).GetValue<decimal>());
    }

    [Fact]
    public async Task WriteToStreamAsync_FromPagedSnapshot_StreamsMultiplePagesAndReconcilesSummary()
    {
        var shopId = Guid.NewGuid();
        var window = new ExportWindow(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31));
        var metadata = CreateMetadata(SalesExportLevel.Summary);

        var row1 = new SalesExportSummaryRowDto(
            "INV-001", new DateTimeOffset(2026, 5, 2, 10, 0, 0, TimeSpan.Zero), new DateOnly(2026, 5, 2),
            "Alice", "Cash", 118m, 0m, 118m, 0m, 100m, 18m, 118m, null, 0m, 0m, 0m, 118m, false, 1);
        var row2 = new SalesExportSummaryRowDto(
            "INV-002", new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero), new DateOnly(2026, 5, 1),
            "Bob", "UPI", 210m, 0m, 210m, 0m, 200m, 10m, 210m, null, 0m, 0m, 0m, 210m, false, 1);

        var inPeriod = CreateAdjustment("RET-1", "INV-001", 59m, 50m, 9m,
            new ReturnAdjustmentSettlement(ReturnSettlementKind.StoreCreditIssued, 59m, null, Guid.NewGuid(), "CN-100"));
        var earlier = CreateAdjustment("RET-0", "INV-PREV", 20m, 16.95m, 3.05m,
            new ReturnAdjustmentSettlement(ReturnSettlementKind.ExternalRefund, 20m, null, null, null));
        var cancellation = CreateCancellation();

        var page2Cursor = new ExportCursor(ExportSource.Sales, row1.SaleDate, Guid.NewGuid());
        var snapshot = Substitute.For<IExportReadSnapshot>();
        snapshot.ReadDistinctTaxRatesAsync(shopId, window, Arg.Any<CancellationToken>())
            .Returns([0m, 5m, 18m]);
        snapshot.ReadPageAsync(shopId, window, SalesExportLevel.Summary, null, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new ExportPage([row1], [], [new(18m, 100m, 18m, 0m, 0m)], [], [], page2Cursor, false));
        snapshot.ReadPageAsync(shopId, window, SalesExportLevel.Summary, page2Cursor, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new ExportPage([row2], [], [new(5m, 200m, 10m, 0m, 0m)], [], [], new(ExportSource.Returns), false));
        snapshot.ReadPageAsync(
                shopId,
                window,
                SalesExportLevel.Summary,
                Arg.Is<ExportCursor?>(c => c != null && c.Stream == ExportSource.Returns),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(new ExportPage(
                [],
                [],
                [new(18m, 0m, 0m, 66.95m, 12.05m)],
                [inPeriod, earlier],
                [],
                new(ExportSource.Cancellations),
                false));
        snapshot.ReadPageAsync(
                shopId,
                window,
                SalesExportLevel.Summary,
                Arg.Is<ExportCursor?>(c => c != null && c.Stream == ExportSource.Cancellations),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(new ExportPage(
                [],
                [],
                [new(0m, 0m, 0m, 0m, 0m) { CancellationTaxableAmount = 200m }],
                [],
                [cancellation],
                null,
                true));

        using var stream = new MemoryStream();
        await CreateSut().WriteToStreamAsync(metadata, snapshot, shopId, window, stream, CancellationToken.None);

        AssertPagedStream(stream);
    }

    private static void AssertPagedStream(MemoryStream stream)
    {
        AssertValidOpenXml(stream);

        stream.Position = 0;
        using var workbook = new XLWorkbook(stream);
        Assert.Equal(
            ["Sales Summary", "Return Adjustments", "Sale Cancellations", "Period Totals"],
            workbook.Worksheets.Select(w => w.Name).ToArray());

        var summary = workbook.Worksheet("Sales Summary");
        var headerRow = FindRow(summary, "Invoice #");
        var totalsRow = FindRow(summary, "TOTALS");

        Assert.Equal("RET-1", summary.Cell(headerRow + 1, FindColumn(summary, headerRow, "Return #")).GetString());
        Assert.Equal("CN-100", summary.Cell(headerRow + 1, FindColumn(summary, headerRow, "Credit Note Issued")).GetString());
        Assert.Equal(59m, summary.Cell(headerRow + 1, FindColumn(summary, headerRow, "Net Sales Amount")).GetValue<decimal>());
        Assert.Equal("Returns on earlier sales", summary.Cell(headerRow + 3, 1).GetString());
        Assert.Equal(79m, summary.Cell(totalsRow, FindColumn(summary, headerRow, "Return Amount")).GetValue<decimal>());
        Assert.Equal(49m, summary.Cell(totalsRow, FindColumn(summary, headerRow, "Net Sales Amount")).GetValue<decimal>());
    }

    [Fact]
    public async Task WriteFromSnapshotWithLimitsAsync_WhenOutputRowsExceedLimit_RefusesBeforeReadingPages()
    {
        var shopId = Guid.NewGuid();
        var window = new ExportWindow(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31));
        var snapshot = Substitute.For<IExportReadSnapshot>();
        snapshot.CountAsync(shopId, window, SalesExportLevel.LineItems, SalesExportFormat.Xlsx, Arg.Any<CancellationToken>())
            .Returns(new ExportCounts(ExportReadLimits.FileRows + 1, 100));

        using var stream = new MemoryStream();
        var result = await SalesExcelStreamingWriter.WriteFromSnapshotWithLimitsAsync(
            CreateMetadata(SalesExportLevel.LineItems),
            snapshot,
            shopId,
            window,
            stream,
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Export.RowLimitExceeded", result.FirstError.Code);
        Assert.Equal(0, stream.Length);
        await snapshot.DidNotReceive().ReadPageAsync(
            Arg.Any<Guid>(),
            Arg.Any<ExportWindow>(),
            Arg.Any<string>(),
            Arg.Any<ExportCursor?>(),
            Arg.Any<int>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WriteToStreamAsync_WhenCancelled_ThrowsOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var dataset = new SalesExportDatasetDto(CreateMetadata(SalesExportLevel.Summary), [], [], [], []);
        using var stream = new MemoryStream();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => CreateSut().WriteToStreamAsync(dataset, stream, cts.Token));
    }

    private static void AssertValidOpenXml(MemoryStream stream)
    {
        stream.Position = 0;
        using var document = SpreadsheetDocument.Open(stream, isEditable: false);
        var validator = new OpenXmlValidator();
        var errors = validator.Validate(document).ToList();
        Assert.Empty(errors);
    }

    private static SalesExportMetadataDto CreateMetadata(string level) =>
        new(
            "Green Mart",
            "12 Market Lane, Mumbai",
            "27ABCDE1234F1Z5",
            "Ravi Kumar",
            new DateTimeOffset(2026, 5, 31, 12, 0, 0, TimeSpan.Zero),
            new DateOnly(2026, 5, 1),
            new DateOnly(2026, 5, 31),
            level);

    private static ReturnAdjustmentEntry CreateAdjustment(
        string returnNumber,
        string invoiceNumber,
        decimal financial,
        decimal taxable,
        decimal tax,
        params ReturnAdjustmentSettlement[] settlements) =>
        new(
            ReturnAdjustmentEntryKind.Return,
            new DateTimeOffset(2026, 5, 4, 12, 0, 0, TimeSpan.Zero),
            new DateOnly(2026, 5, 4),
            Guid.NewGuid(),
            returnNumber,
            new DateTimeOffset(2026, 5, 4, 12, 0, 0, TimeSpan.Zero),
            new DateOnly(2026, 5, 4),
            Guid.NewGuid(),
            invoiceNumber,
            new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero),
            new DateOnly(2026, 5, 1),
            "Alice",
            "proportional-line-tax/1",
            financial,
            financial,
            taxable,
            tax,
            0m,
            [new ReturnAdjustmentTaxComponent(18m, taxable, tax)],
            settlements,
            [],
            null);

    private static SaleCancellationAdjustmentEntry CreateCancellation() =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "SC-001",
            "INV-CANCEL",
            new DateOnly(2026, 5, 1),
            new DateOnly(2026, 5, 5),
            new DateTimeOffset(2026, 5, 5, 9, 0, 0, TimeSpan.Zero),
            "Asia/Kolkata",
            "Duplicate entry",
            "receipt-cash-due/1",
            new("Green Mart Legal", "Green Mart", "Mumbai", "27", "Maharashtra", null, TaxRegime.Unregistered),
            new("Charlie", null, null, null, null, null),
            200m,
            200m,
            100m,
            100m,
            100m,
            100m,
            []);

    private static int FindRow(IXLWorksheet sheet, string label) =>
        sheet.RowsUsed().Select(r => r.RowNumber()).First(row => sheet.Cell(row, 1).GetString() == label);

    private static int FindColumn(IXLWorksheet sheet, int row, string header)
    {
        for (var col = 1; col <= sheet.ColumnCount(); col++)
        {
            if (sheet.Cell(row, col).GetString() == header)
            {
                return col;
            }
        }

        return 0;
    }
}
