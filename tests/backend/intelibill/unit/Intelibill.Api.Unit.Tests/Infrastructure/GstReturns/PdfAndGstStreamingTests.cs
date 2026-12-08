using System.Text;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.GstReturns.Gstr2b.DTOs;
using Intelibill.Application.Features.GstReturns.Gstr2b.Queries;
using Intelibill.Application.Features.GstReturns.Gstr3b;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Services.Exports;
using Intelibill.Infrastructure.Services.GstReturns;

namespace Intelibill.Api.Unit.Tests.Infrastructure.GstReturns;

public sealed class PdfAndGstStreamingTests
{
    private static (
        SalesPdfExportRenderer SalesPdf,
        Gstr1JsonRenderer Gstr1Json,
        Gstr1ExcelRenderer Gstr1Excel,
        Gstr2bWorkbookRenderer Gstr2bExcel,
        Gstr3bExcelRenderer Gstr3bExcel,
        Gstr3bPdfExportRenderer Gstr3bPdf) CreateSut() =>
        (new(), new(), new(), new(), new(), new());

    [Fact]
    public async Task SalesPdfExportRenderer_WriteToStreamAsync_WritesValidPdf()
    {
        var (salesPdf, _, _, _, _, _) = CreateSut();
        var dataset = new SalesExportDatasetDto(
            new(
                "Green Mart",
                "12 Market Lane",
                "27ABCDE1234F1Z5",
                "Owner",
                new DateTimeOffset(2026, 5, 31, 10, 0, 0, TimeSpan.Zero),
                new DateOnly(2026, 5, 1),
                new DateOnly(2026, 5, 31),
                SalesExportLevel.Summary),
            [],
            [],
            [],
            []);

        using var stream = new MemoryStream();
        await salesPdf.WriteToStreamAsync(dataset, stream, CancellationToken.None);

        Assert.True(stream.ToArray().AsSpan().StartsWith("%PDF-"u8));
    }

    [Fact]
    public async Task Gstr1JsonRenderer_WriteToStreamAsync_MatchesRenderJsonAndHashExactly()
    {
        var (_, gstr1Json, _, _, _, _) = CreateSut();
        var report = Gstr1JsonRendererTests.BuildSampleReport();
        var expected = gstr1Json.Render(report);

        using var stream = new MemoryStream();
        var hash = await gstr1Json.WriteToStreamAsync(report, stream, CancellationToken.None);

        Assert.Equal(expected.FiguresHash, hash);
        Assert.Equal(expected.CanonicalJson, Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task Gstr1ExcelRenderer_WriteToStreamAsync_ProducesValidNineSheetWorkbook()
    {
        var (_, _, gstr1Excel, _, _, _) = CreateSut();
        var report = Gstr1JsonRendererTests.BuildSampleReport();

        using var stream = new MemoryStream();
        await gstr1Excel.WriteToStreamAsync(report, stream, CancellationToken.None);

        AssertValidOpenXml(stream);

        stream.Position = 0;
        using var workbook = new XLWorkbook(stream);
        Assert.Equal(
            ["b2b,sez,de", "b2cl", "b2cs", "cdnr", "cdnur", "exemp", "hsn(b2b)", "hsn(b2c)", "docs"],
            workbook.Worksheets.Select(ws => ws.Name).ToArray());

        var b2b = workbook.Worksheet("b2b,sez,de");
        Assert.Equal("29ZZZZZ2002Q1ZY", b2b.Cell(2, 1).GetString());
        Assert.Equal(XLDataType.DateTime, b2b.Cell(2, 4).DataType);
        Assert.Equal("dd-MMM-yyyy", b2b.Cell(2, 4).Style.DateFormat.Format);
        Assert.Equal(1180m, b2b.Cell(2, 5).GetValue<decimal>());
        Assert.Equal("29-Karnataka", b2b.Cell(2, 6).GetString());
        Assert.Equal("@", b2b.Cell(2, 6).Style.NumberFormat.Format);

        var hsnB2b = workbook.Worksheet("hsn(b2b)");
        Assert.Equal("8471", hsnB2b.Cell(2, 1).GetString());
        Assert.Equal("@", hsnB2b.Cell(2, 1).Style.NumberFormat.Format);
        Assert.Equal(1062m, hsnB2b.Cell(2, 5).GetValue<decimal>());
    }

    [Theory]
    [InlineData(Gstr2bExportKind.Reconciliation, 5)]
    [InlineData(Gstr2bExportKind.ImsAdvice, 1)]
    public async Task Gstr2bWorkbookRenderer_WriteToStreamAsync_ProducesValidWorkbook(
        Gstr2bExportKind kind,
        int expectedSheetCount)
    {
        var (_, _, _, gstr2bExcel, _, _) = CreateSut();
        var report = CreateGstr2bReport();

        using var stream = new MemoryStream();
        await gstr2bExcel.WriteToStreamAsync(report, kind, stream, CancellationToken.None);

        AssertValidOpenXml(stream);

        stream.Position = 0;
        using var workbook = new XLWorkbook(stream);
        Assert.Equal(expectedSheetCount, workbook.Worksheets.Count);
        var advice = workbook.Worksheet("IMS advice");
        Assert.Equal("29ZZZZZ2002Q1ZY", advice.Cell(2, 1).GetString());
        Assert.Contains("Review these suggestions", advice.Cell(4, 1).GetString());
    }

    [Fact]
    public async Task Gstr3bRenderers_WriteToStreamAsync_StreamValidExcelAndPdf()
    {
        var (_, _, _, _, gstr3bExcel, gstr3bPdf) = CreateSut();
        var data = CreateGstr3bData();

        using var excelStream = new MemoryStream();
        await gstr3bExcel.WriteToStreamAsync(data, excelStream, CancellationToken.None);
        excelStream.Position = 0;
        using (var workbook = new XLWorkbook(excelStream))
        {
            var sheet = workbook.Worksheet("GSTR-3B");
            Assert.Equal("3.1(a)", sheet.Cell("A3").GetString());
            Assert.Equal(800m, sheet.Cell("C3").GetValue<decimal>());
        }

        using var pdfStream = new MemoryStream();
        await gstr3bPdf.WriteToStreamAsync(data, pdfStream, CancellationToken.None);
        Assert.True(pdfStream.ToArray().AsSpan().StartsWith("%PDF-"u8));
    }

    [Fact]
    public async Task AllStreamingRenderers_WhenCancelled_ThrowOperationCanceledException()
    {
        var (salesPdf, gstr1Json, gstr1Excel, gstr2bExcel, gstr3bExcel, gstr3bPdf) = CreateSut();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var report = Gstr1JsonRendererTests.BuildSampleReport();
        var gstr2bReport = CreateGstr2bReport();
        var gstr3bData = CreateGstr3bData();
        var salesDataset = new SalesExportDatasetDto(
            new("Shop", "Addr", null, "Owner", DateTimeOffset.UtcNow, new(2026, 5, 1), new(2026, 5, 31), SalesExportLevel.Summary),
            [],
            [],
            [],
            []);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => salesPdf.WriteToStreamAsync(salesDataset, new MemoryStream(), cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => gstr1Json.WriteToStreamAsync(report, new MemoryStream(), cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => gstr1Excel.WriteToStreamAsync(report, new MemoryStream(), cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => gstr2bExcel.WriteToStreamAsync(
                gstr2bReport, Gstr2bExportKind.Reconciliation, new MemoryStream(), cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => gstr3bExcel.WriteToStreamAsync(gstr3bData, new MemoryStream(), cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => gstr3bPdf.WriteToStreamAsync(gstr3bData, new MemoryStream(), cts.Token));
    }

    private static void AssertValidOpenXml(MemoryStream stream)
    {
        stream.Position = 0;
        using var document = SpreadsheetDocument.Open(stream, isEditable: false);
        Assert.Empty(new OpenXmlValidator().Validate(document));
    }

    private static Gstr2bReport CreateGstr2bReport()
    {
        var amounts = new Gstr2bMoneyDto(1000m, 180m, 0m, 0m, 0m, 1180m);
        var portal = new Gstr2bDocumentDto(
            Guid.NewGuid(),
            "SUP-001",
            new DateOnly(2026, 5, 10),
            "29ZZZZZ2002Q1ZY",
            "Supplier Co",
            Gstr2bDocumentKind.Invoice,
            Gstr2bSection.B2b,
            "29",
            false,
            Gstr2bItcAvailability.Available,
            amounts);
        var match = new Gstr2bMatchDto(
            Guid.NewGuid(),
            "KEY-1",
            Gstr2bMatchOutcome.Matched,
            portal.Id,
            null,
            portal,
            null,
            Gstr2bDifference.None,
            new Gstr2bMoneyDto(0m, 0m, 0m, 0m, 0m, 0m),
            false,
            ImsAdvice.Accept,
            "Matched");
        var importSummary = new Gstr2bImportDto(
            Guid.NewGuid(),
            1,
            "2026-05",
            1,
            new DateOnly(2026, 6, 14),
            "1.0",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            true);
        var summary = new Gstr2bSummaryDto(
            "2026-05",
            "29AAAAA0000A1Z5",
            importSummary,
            new Dictionary<Gstr2bMatchOutcome, int> { [Gstr2bMatchOutcome.Matched] = 1 },
            amounts,
            amounts,
            0,
            false,
            new Dictionary<ImsAdvice, int> { [ImsAdvice.Accept] = 1 },
            false);

        return new Gstr2bReport(summary, [match], [], []);
    }

    private static Gstr3bExportData CreateGstr3bData()
    {
        var figures = new Gstr3bFiguresDto(
            "current-hash",
            [
                new(
                    nameof(Gstr3bRowCode.R31a),
                    new(800, 42m, 0, 0, 0),
                    new(800, 42m, 0, 0, 0),
                    new(0, 0, 0, 0, 0),
                    false,
                    []),
            ],
            [],
            [],
            [],
            "Filed",
            [],
            default,
            default,
            default,
            [],
            []);
        var worksheet = new Gstr3bWorksheetDto(
            "29AAAAA0000A1Z5",
            "2026-05",
            new DateOnly(2026, 5, 1),
            new DateOnly(2026, 5, 31),
            nameof(GstReturnStatus.Filed),
            figures,
            null,
            null,
            null,
            null,
            ChangedSinceFiling: false,
            CanPrepare: true,
            CanFile: false);
        return new Gstr3bExportData(worksheet, figures, "current", new DateTimeOffset(2026, 5, 31, 10, 0, 0, TimeSpan.Zero));
    }
}
