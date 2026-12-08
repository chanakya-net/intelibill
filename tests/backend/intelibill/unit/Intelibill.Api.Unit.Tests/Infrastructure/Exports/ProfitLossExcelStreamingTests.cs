using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Intelibill.Application.Features.Exports.ProfitLoss.DTOs;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Infrastructure.Services.Exports;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Exports;

public sealed class ProfitLossExcelStreamingTests
{
    private static ProfitLossExcelExportRenderer CreateSut() => new();

    [Fact]
    public async Task WriteToStreamAsync_Dataset_OpensInClosedXmlPassesValidatorAndPreservesValues()
    {
        var dataset = CreateDataset(unavailableOperatingProfit: true);
        using var stream = new MemoryStream();

        await CreateSut().WriteToStreamAsync(dataset, stream, CancellationToken.None);

        stream.Position = 0;
        using (var document = SpreadsheetDocument.Open(stream, isEditable: false))
        {
            Assert.Empty(new OpenXmlValidator().Validate(document));
        }

        stream.Position = 0;
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet("Profit & Loss");
        Assert.Equal("Green Mart", sheet.Cell(1, 2).GetString());

        var headerRow = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Reference").RowNumber();
        Assert.Equal(28, headerRow);
        Assert.Equal("=Literal", sheet.Cell(headerRow + 1, 1).GetString());
        Assert.False(sheet.Cell(headerRow + 1, 1).HasFormula);
        Assert.Equal(118m, sheet.Cell(headerRow + 1, 8).GetValue<decimal>());
        Assert.Equal("Reversal, Service costs unmodeled", sheet.Cell(headerRow + 1, 13).GetString());

        var operating = sheet.RowsUsed().Single(r => r.Cell(1).GetString() == "Operating profit").Cell(2);
        Assert.Equal("Not available", operating.GetString());
    }

    [Fact]
    public async Task WriteToStreamAsync_AsyncEnumerableRows_StreamsAllRowsToWorkbook()
    {
        var dataset = CreateDataset(unavailableOperatingProfit: false);
        using var stream = new MemoryStream();

        await CreateSut().WriteToStreamAsync(
            dataset.Metadata,
            dataset.Summary,
            ToAsyncEnumerable(dataset.Rows),
            stream,
            CancellationToken.None);

        stream.Position = 0;
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet("Profit & Loss");
        var headerRow = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Reference").RowNumber();
        Assert.Equal("=Literal", sheet.Cell(headerRow + 1, 1).GetString());
        Assert.Equal(80m, sheet.RowsUsed().Single(r => r.Cell(1).GetString() == "Operating profit").Cell(2).GetValue<decimal>());
    }

    [Fact]
    public async Task WriteToStreamAsync_WhenCancelled_ThrowsOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => CreateSut().WriteToStreamAsync(CreateDataset(false), stream, cts.Token));
    }

    private static ProfitLossExportDatasetDto CreateDataset(bool unavailableOperatingProfit)
    {
        var metadata = new ProfitLossExportMetadataDto(
            "Green Mart",
            "12 Market Lane, Mumbai",
            "Ravi Kumar",
            new DateTimeOffset(2026, 5, 31, 12, 0, 0, TimeSpan.Zero),
            new DateOnly(2026, 5, 1),
            new DateOnly(2026, 5, 31),
            "all",
            null,
            "xlsx");

        var economics = new ProfitLossEconomicsDto(
            2,
            "recorded-sale-cost/1",
            200m,
            100m,
            0m,
            0m,
            100m,
            20m,
            unavailableOperatingProfit ? null : 80m,
            50m,
            100m,
            unavailableOperatingProfit ? 1 : 0,
            unavailableOperatingProfit ? 20m : 0m,
            unavailableOperatingProfit ? "UnclassifiedExpenses" : "Complete",
            ["purchase-tax-recoverability-unmodeled"]);

        var summary = new ProfitLossExportSummaryDto(100m, 200m, 100m, 100m, 1, 0, 0, economics);
        var row = new ProfitLossExportRowDto(
            "=Literal",
            new DateTimeOffset(2026, 5, 10, 8, 30, 0, TimeSpan.Zero),
            "Sale",
            "Alice",
            80m,
            0m,
            100m,
            118m,
            20m,
            38m,
            47.5m,
            new(2, 100m, 80m, 0m, 0m, 20m, 20m, 25m, true),
            IsReversal: true);

        return new ProfitLossExportDatasetDto(metadata, summary, [row]);
    }

    private static async IAsyncEnumerable<ProfitLossExportRowDto> ToAsyncEnumerable(
        IEnumerable<ProfitLossExportRowDto> items)
    {
        foreach (var item in items)
        {
            await Task.Yield();
            yield return item;
        }
    }
}
