using System.Globalization;
using ClosedXML.Excel;
using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Services.Exports;

namespace Intelibill.Api.Unit.Tests.Infrastructure.GstReturns;

public sealed class Gstr3bExportRendererTests
{
    [Fact]
    public void Excel_UsesNumericCellsAndPreservesUnavailableComparison()
    {
        var (excel, _) = CreateSut();

        using var content = new MemoryStream(excel.Render(CreateData(), CancellationToken.None));
        using var workbook = new XLWorkbook(content);

        var worksheet = workbook.Worksheet("GSTR-3B");
        Assert.Equal("Books", worksheet.Cell("C1").GetString());
        Assert.Equal("3.1(a)", worksheet.Cell("A3").GetString());
        Assert.Equal(800m, worksheet.Cell("C3").GetValue<decimal>());
        Assert.Equal(XLDataType.Number, worksheet.Cell("N3").DataType);
        Assert.Equal("-1.01", worksheet.Cell("N3").GetFormattedString(CultureInfo.InvariantCulture));
        Assert.NotEqual(worksheet.Cell("M3").Style.Fill.BackgroundColor, worksheet.Cell("N3").Style.Fill.BackgroundColor);
        Assert.Equal(worksheet.Cell("M3").Style.Fill.BackgroundColor, worksheet.Cell("O3").Style.Fill.BackgroundColor);
        Assert.Equal("Unavailable", worksheet.Cell("H4").GetString());
        Assert.Equal(33m, workbook.Worksheet("3.2 by POS").Cell("C3").GetValue<decimal>());
        Assert.Equal("Intrastate value", workbook.Worksheet("Table 5").Cell("C1").GetString());
        Assert.Equal(100m, workbook.Worksheet("Table 5").Cell("C2").GetValue<decimal>());
    }

    [Fact]
    public void Excel_CarriesSnapshotProvenanceAndMissingSelfInvoiceReferences()
    {
        var (excel, _) = CreateSut();

        using var content = new MemoryStream(excel.Render(CreateData(), CancellationToken.None));
        using var workbook = new XLWorkbook(content);

        var about = workbook.Worksheet("About");
        Assert.Contains(about.CellsUsed(), cell => cell.GetString() == "filed-figures-hash");
        Assert.Contains(about.CellsUsed(), cell => cell.GetString() == "current-figures-hash");
        Assert.Contains(about.CellsUsed(), cell => cell.GetString() == "2026-12-07 09:30:00 UTC");

        var rcm = workbook.Worksheet("RCM documentation");
        Assert.Equal("=AB-42", rcm.Cell("A2").GetString());
        Assert.False(rcm.Cell("A2").HasFormula);
        Assert.Equal("Yes", rcm.Cell("B2").GetString());
        Assert.Equal("No", rcm.Cell("C2").GetString());
    }

    [Fact]
    public void Excel_ReportsEffectiveReversalWithOriginalAdjustmentId()
    {
        var (excel, _) = CreateSut();
        var data = CreateData();
        var original = new Gstr3bAdjustmentDto(Guid.NewGuid(), nameof(Gstr3bRowCode.R4B1), nameof(Gstr3bAdjustmentBasis.Rule42),
            new Gstr3bAmounts(0, 90, 0, 0, 0), "Permanent reversal", Guid.NewGuid(), data.GeneratedAt, null);
        var reversal = original with
        {
            Id = Guid.NewGuid(),
            Reason = "Earlier adjustment was duplicated",
            ReversesAdjustmentId = original.Id,
        };
        data = data with { Figures = data.Figures with { Adjustments = [original, reversal] } };

        using var content = new MemoryStream(excel.Render(data, CancellationToken.None));
        using var workbook = new XLWorkbook(content);

        var adjustments = workbook.Worksheet("Adjustments");
        Assert.Equal(90m, adjustments.Cell("D3").GetValue<decimal>());
        Assert.Equal(-90m, adjustments.Cell("D4").GetValue<decimal>());
        Assert.Equal(original.Id.ToString(), adjustments.Cell("K4").GetString());
    }

    [Fact]
    public void Pdf_RendersWorksheetAsPdf()
    {
        var (_, pdf) = CreateSut();

        var content = pdf.Render(CreateData(), CancellationToken.None);

        Assert.True(content.AsSpan().StartsWith("%PDF-"u8));
    }

    private static (Gstr3bExcelRenderer Excel, Gstr3bPdfExportRenderer Pdf) CreateSut() => (new(), new());

    private static Gstr3bExportData CreateData()
    {
        var filed = new Gstr3bFiguresDto(
            "filed-figures-hash",
            [
                new(nameof(Gstr3bRowCode.R31a), new(800, 42.12m, 1, 0, 0), new(800, 43.13m, 0, 0, 0),
                    new(0, -1.01m, 1, 0, 0), true, []),
                new(nameof(Gstr3bRowCode.R31d), new(350, 0, 25, 25, 0), null, null, false, []),
                new(nameof(Gstr3bRowCode.R5CompExemptNil), new(50, 0, 0, 0, 0), null, null, false, [], 100),
            ],
            [new("33", "Unregistered", new(33, 5.94m, 0, 0, 0), null, null, false)],
            [],
            [new("Gstr2bOpenCases", 1)],
            "Filed",
            [new("2026-10", 2, new DateOnly(2026, 11, 14))],
            default,
            default,
            default,
            [],
            [new("=AB-42", true, false)]);
        var current = filed with { FiguresHash = "current-figures-hash" };
        var worksheet = new Gstr3bWorksheetDto(
            "29ABCDE1234F1Z5",
            "2026-10",
            new DateOnly(2026, 10, 1),
            new DateOnly(2026, 10, 31),
            nameof(GstReturnStatus.Filed),
            current,
            null,
            filed,
            null,
            filed.FiguresHash,
            ChangedSinceFiling: true,
            CanPrepare: false,
            CanFile: false);
        return new(worksheet, filed, "filed", new DateTimeOffset(2026, 12, 7, 9, 30, 0, TimeSpan.Zero));
    }
}
