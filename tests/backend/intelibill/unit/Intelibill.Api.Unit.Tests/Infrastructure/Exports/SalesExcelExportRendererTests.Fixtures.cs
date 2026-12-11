using ClosedXML.Excel;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Services.Exports;

namespace Intelibill.Api.Unit.Tests.Infrastructure.Exports;

public sealed partial class SalesExcelExportRendererTests
{
    private static async Task<IXLWorksheet> RenderAdjustmentsAsync(IReadOnlyList<ReturnAdjustmentEntry> adjustments)
    {
        var dataset = new SalesExportDatasetDto(Metadata(SalesExportLevel.LineItems), [], [], [], adjustments);
        var result = await new SalesExcelExportRenderer().RenderAsync(dataset, CancellationToken.None);
#pragma warning disable CA2000 // The request payload must remain available until the send completes.
        var workbook = new XLWorkbook(new MemoryStream(result.Content));
#pragma warning restore CA2000
        Assert.True(workbook.TryGetWorksheet("Sales Line Items", out _));
        return workbook.Worksheet("Return Adjustments");
    }

    private static SalesExportMetadataDto Metadata(string level) =>
        new(
            "Green Mart",
            "12 Market Lane, Mumbai",
            "27ABCDE1234F1Z5",
            "Ravi Kumar",
            DateTimeOffset.UtcNow,
            new DateOnly(2026, 5, 1),
            new DateOnly(2026, 5, 31),
            level);

    private static ReturnAdjustmentEntry Adjustment(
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
            OriginalReturnedGross: financial < 0m ? -118m : 118m,
            financial,
            taxable,
            tax,
            0m,
            tax == 0m ? [] : [new ReturnAdjustmentTaxComponent(18m, taxable, tax)],
            settlements,
            [],
            null);

    private static int FindRow(IXLWorksheet sheet, string label)
    {
        return sheet.RowsUsed().Select(r => r.RowNumber())
            .First(row => sheet.Cell(row, 1).GetString() == label);
    }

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

    private static void AssertMetadataValue(IXLWorksheet sheet, string label, string value)
    {
        var row = FindRow(sheet, label);
        Assert.Equal(value, sheet.Cell(row, 2).GetString());
    }
}
