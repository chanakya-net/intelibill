using System.Text.Json;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class Gstr2bImportTests
{
    [Fact]
    public async Task Worksheet_SeparatesMissingComparisonAndClaimsOneMatchedBill()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        var supplierGstin = TestTaxProfile.NewGstin();
        var supplier = await CreateSupplierAsync(shop, supplierGstin);
        await RecordBillAsync(shop, supplier, "BILL/0001");
        const string url = "/api/gst-returns/gstr3b?period=2026-10";

        using var missing = await GetJsonAsync(shop, url);
        var missingRow = FindWorksheetRow(missing.RootElement, "R4A5");
        Assert.Equal(JsonValueKind.Null, missingRow.GetProperty("autoPopulated").ValueKind);
        Assert.Equal(0m, missingRow.GetProperty("books").GetProperty("cgst").GetDecimal());
        Assert.Equal(9m, missing.RootElement.GetProperty("current").GetProperty("onlyInBooks").GetProperty("cgst").GetDecimal());

        await ImportAsync(shop, Statement(gstin, supplierGstin, 100m), Guid.NewGuid());
        using var matched = await GetJsonAsync(shop, url);
        var matchedRow = FindWorksheetRow(matched.RootElement, "R4A5");
        Assert.Equal(9m, matchedRow.GetProperty("books").GetProperty("cgst").GetDecimal());
        Assert.Equal(9m, matchedRow.GetProperty("autoPopulated").GetProperty("sgst").GetDecimal());
        Assert.Equal(0m, matchedRow.GetProperty("difference").GetProperty("cgst").GetDecimal());
        using var repeated = await GetJsonAsync(shop, url);
        Assert.Equal(matched.RootElement.GetProperty("current").GetProperty("figuresHash").GetString(),
            repeated.RootElement.GetProperty("current").GetProperty("figuresHash").GetString());
    }

    [Fact]
    public async Task Worksheet_StatementQueriesDoNotGrowWithTheImportedDocumentCount()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        var supplier = TestTaxProfile.NewGstin();
        await using var scope = _factory.Services.CreateAsyncScope();
        var counter = scope.ServiceProvider.GetServices<IInterceptor>().OfType<ReportQueryCounter>().Single();
        const string query = "/api/gst-returns/gstr3b?period=2026-10";

        await ImportAsync(shop, Statement(gstin, supplier, 100m), Guid.NewGuid());
        counter.Take();
        using var first = await GetJsonAsync(shop, query);
        var firstCount = counter.Take();
        await ImportAsync(shop, MultiDocumentStatement(gstin, supplier), Guid.NewGuid());
        counter.Take();
        using var second = await GetJsonAsync(shop, query);
        var secondCount = counter.Take();

        Assert.Equal(firstCount, secondCount);
        Assert.InRange(secondCount, 1, 12);
    }

    [Fact]
    public async Task Worksheet_ShowsBookCreditHeldWhenMatchedTaxExceedsTheStatementWithinTolerance()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        var supplierGstin = TestTaxProfile.NewGstin();
        await RecordBillAsync(shop, await CreateSupplierAsync(shop, supplierGstin), "BILL/0001");
        var text = Statement(gstin, supplierGstin, 100m).GetRawText()
            .Replace("\"cgst\":9,", "\"cgst\":8.5,", StringComparison.Ordinal);
        using var statement = JsonDocument.Parse(text);
        await ImportAsync(shop, statement.RootElement, Guid.NewGuid());

        using var report = await GetJsonAsync(shop, "/api/gst-returns/gstr3b?period=2026-10");
        var row = FindWorksheetRow(report.RootElement, "R4A5");
        var figures = report.RootElement.GetProperty("current");
        Assert.Equal(8.50m, row.GetProperty("books").GetProperty("cgst").GetDecimal());
        Assert.Equal(0.50m, figures.GetProperty("heldItc").GetProperty("cgst").GetDecimal());
        Assert.Contains(figures.GetProperty("checklist").EnumerateArray(),
            item => item.GetProperty("code").GetString() == "BooksItcAbovePortal");
    }

    private static JsonElement FindWorksheetRow(JsonElement worksheet, string code) =>
        Assert.Single(worksheet.GetProperty("current").GetProperty("rows").EnumerateArray(),
            row => row.GetProperty("code").GetString() == code);
}
