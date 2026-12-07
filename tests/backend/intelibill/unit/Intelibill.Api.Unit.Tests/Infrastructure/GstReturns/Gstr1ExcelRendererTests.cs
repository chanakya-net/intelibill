using ClosedXML.Excel;
using Intelibill.Infrastructure.Services.GstReturns;

namespace Intelibill.Api.Unit.Tests.Infrastructure.GstReturns;

public sealed class Gstr1ExcelRendererTests
{
    private static readonly string[] ExpectedSheets =
    [
        "b2b,sez,de",
        "b2cl",
        "b2cs",
        "cdnr",
        "cdnur",
        "exemp",
        "hsn(b2b)",
        "hsn(b2c)",
        "docs",
    ];

    [Fact]
    public void Render_ProducesAllNineSheetsWithTypedCellsAndTextFormattedCodes()
    {
        var report = Gstr1JsonRendererTests.BuildSampleReport();
        var bytes = new Gstr1ExcelRenderer().Render(report, CancellationToken.None);

        using var stream = new MemoryStream(bytes);
        using var workbook = new XLWorkbook(stream);

        Assert.Equal(ExpectedSheets, workbook.Worksheets.Select(ws => ws.Name).ToArray());

        var b2b = workbook.Worksheet("b2b,sez,de");
        Assert.Equal("GSTIN/UIN of Recipient", b2b.Cell(1, 1).GetString());
        Assert.Equal("29ZZZZZ2002Q1ZY", b2b.Cell(2, 1).GetString());
        Assert.Equal("A/2627/000001", b2b.Cell(2, 3).GetString());
        Assert.Equal(XLDataType.DateTime, b2b.Cell(2, 4).DataType);
        Assert.Equal("dd-MMM-yyyy", b2b.Cell(2, 4).Style.DateFormat.Format);
        Assert.Equal(1180m, b2b.Cell(2, 5).GetValue<decimal>());
        Assert.Equal("29-Karnataka", b2b.Cell(2, 6).GetString());
        Assert.Equal("@", b2b.Cell(2, 6).Style.NumberFormat.Format);

        var b2cl = workbook.Worksheet("b2cl");
        Assert.Equal("33-Tamil Nadu", b2cl.Cell(2, 4).GetString());

        var hsnB2b = workbook.Worksheet("hsn(b2b)");
        Assert.Equal("8471", hsnB2b.Cell(2, 1).GetString());
        Assert.Equal("@", hsnB2b.Cell(2, 1).Style.NumberFormat.Format);
        Assert.Equal(1062m, hsnB2b.Cell(2, 5).GetValue<decimal>());

        var hsnB2c = workbook.Worksheet("hsn(b2c)");
        Assert.Equal("NA", hsnB2c.Cell(2, 3).GetString());
        Assert.Equal(0m, hsnB2c.Cell(2, 4).GetValue<decimal>());

        var docs = workbook.Worksheet("docs");
        Assert.Equal("Invoices for outward supply", docs.Cell(2, 1).GetString());
        Assert.Equal(2, docs.Cell(2, 4).GetValue<int>());
        Assert.Equal("Credit Note", docs.Cell(3, 1).GetString());
    }
}
