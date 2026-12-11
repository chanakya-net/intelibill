using System.Globalization;
using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed partial class Gstr2bImportTests(PostgreSqlTestFixture fixture)
    : GstReturnTestBase(fixture, services => services.AddSingleton<IInterceptor, ReportQueryCounter>())
{
    private const string Route = "/api/gst-returns/gstr2b";
    private const string October = "2026-10";

    [Fact]
    public async Task ImportVersions_KeepPreviousEvidenceAndReplayExactBytes()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        var supplier = TestTaxProfile.NewGstin();
        var first = Statement(gstin, supplier, 100m);
        var key = Guid.NewGuid();
        var result = await ImportAsync(shop, first, key);
        Assert.Equal(1, result.GetProperty("version").GetInt32());
        Assert.Equal(1, result.GetProperty("documentCount").GetInt32());
        var id = result.GetProperty("id").GetGuid();

        Assert.Equal(id, (await ImportAsync(shop, first, key)).GetProperty("id").GetGuid());
        Assert.Equal(id, (await ImportAsync(shop, first, Guid.NewGuid())).GetProperty("id").GetGuid());
        var changed = Statement(gstin, supplier, 101m);
        using var conflict = await SendAsync(shop, HttpMethod.Post, $"{Route}/imports", Upload(changed, key));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        var latest = await ImportAsync(shop, changed, Guid.NewGuid());
        Assert.Equal(2, latest.GetProperty("version").GetInt32());
        using var listed = await GetJsonAsync(shop, $"{Route}/imports?period={October}");
        var versions = listed.RootElement.EnumerateArray().ToArray();
        Assert.Equal(2, versions.Length);
        Assert.True(Assert.Single(versions, x => x.GetProperty("version").GetInt32() == 2).GetProperty("isCurrent").GetBoolean());
        Assert.False(Assert.Single(versions, x => x.GetProperty("id").GetGuid() == id).GetProperty("isCurrent").GetBoolean());

        using var cases = await GetJsonAsync(shop, $"{Route}/cases?period={October}");
        var item = Assert.Single(cases.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("OnlyIn2B", item.GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task Import_RefusesAnotherRecipientAndFiledReturn()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var supplier = TestTaxProfile.NewGstin();
        using var wrong = await SendAsync(shop, HttpMethod.Post, $"{Route}/imports",
            Upload(Statement(TestTaxProfile.NewGstin(), supplier, 100m), Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains("Gstr2b.RecipientGstinMismatch", await wrong.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var month = new DateOnly(2026, 10, 1);
        var hash = await ComputeCurrentHashAsync(shop, GstReturnType.Gstr3b, GstPeriodKind.Month, month);
        await PrepareReturnAsync(shop, "gstr3b", October, hash);
        await FileReturnAsync(shop, "gstr3b", October, hash, new DateOnly(2026, 11, 17));
        var gstin = await ReadGstinAsync(shop);
        using var filed = await SendAsync(shop, HttpMethod.Post, $"{Route}/imports",
            Upload(Statement(gstin, supplier, 100m), Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Conflict, filed.StatusCode);
        Assert.Contains("GstReturn.AlreadyFiled", await filed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BothWorkbooks_AreExcelWithReadableSheets()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 18, 8, 0));
        var gstin = await ReadGstinAsync(shop);
        await ImportAsync(shop, Statement(gstin, TestTaxProfile.NewGstin(), 100m), Guid.NewGuid());

        foreach (var kind in new[] { "reconciliation", "ims-advice" })
        {
            using var response = await SendAsync(shop, HttpMethod.Get, $"{Route}/export?period={October}&kind={kind}&format=xlsx");
            response.EnsureSuccessStatusCode();
            await using var content = await response.Content.ReadAsStreamAsync();
            using var workbook = new XLWorkbook(content);
            Assert.Contains(workbook.Worksheets, sheet => sheet.Name == "IMS advice");
            Assert.NotEmpty(workbook.Worksheet("IMS advice").RowsUsed());
        }
    }

    private async Task<string> ReadGstinAsync(Shop shop) =>
        await ScalarAsync<string>("SELECT gst_number FROM shops WHERE id = @id", ("id", shop.ShopId));

    private static async Task<JsonElement> ImportAsync(Shop shop, JsonElement statement, Guid key)
    {
        using var response = await SendAsync(shop, HttpMethod.Post, $"{Route}/imports", Upload(statement, key));
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, content);
        using var body = JsonDocument.Parse(content);
        return body.RootElement.Clone();
    }

    private static object Upload(JsonElement document, Guid key) =>
        new { operationId = key.ToString(), period = October, format = "json", document };

    private static JsonElement Statement(string gstin, string supplier, decimal taxable, string number = "BILL/0001") =>
        JsonSerializer.SerializeToElement(new
        {
            data = new
            {
                gstin,
                rtnprd = "102026",
                version = "1.0",
                gendt = new DateOnly(2026, 11, 14).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                docdata = new
                {
                    b2b = new[]
                {
                    new
                    {
                        ctin = supplier,
                        trdnm = "Test supplier",
                        inv = new[]
                        {
                            new { inum = number, dt = "18-10-2026", val = taxable + 18m, pos = "29", rev = "N", itcavl = "Y",
                                txval = taxable, igst = 0m, cgst = 9m, sgst = 9m, cess = 0m },
                        },
                    },
                },
                },
            },
        });
}
