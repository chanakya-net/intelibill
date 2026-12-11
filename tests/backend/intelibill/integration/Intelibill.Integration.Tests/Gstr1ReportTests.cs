using System.Globalization;
using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using Intelibill.Domain.Enums;

namespace Intelibill.Integration.Tests;

/// <summary>
/// End-to-end GSTR-1 report, JSON/Excel export, real <c>Gstr1FiguresSource</c> prepare/file hash binding,
/// blocking checklist enforcement, immutable filed snapshot reads, and RLS/regime guards.
/// </summary>
[Collection("Integration Tests")]
public sealed class Gstr1ReportTests(PostgreSqlTestFixture fixture)
    : BusinessPostingPeriodTestBase(fixture)
{
    private const string ValidArn = "AA291026123456A";

    [Fact]
    public async Task Gstr1SummaryExportPrepareAndFile_EndToEndWithRealFiguresSource()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        var buyerId = await AddRegisteredCustomerAsync(shop);
        Clock.Set(Utc(2026, 10, 5, 10, 0));

        // 1) B2B registered sale + return (credit note) + B2C walk-in sale in October 2026.
        var b2bInvoice = await SellAsync(shop, stock, customerId: buyerId, paid: 118m);
        await SellAsync(shop, stock);
        await ReturnAsync(shop, b2bInvoice);

        var summaryHash = await ReadOriginalSummaryHashAsync(shop);

        // 3) JSON export returns X-Gst-Figures-Hash matching summary & canonical portal JSON.
        using var jsonResp = await SendAsync(shop, HttpMethod.Get, "/api/gst-returns/gstr1/2026-10/gstr1/export?format=json");
        Assert.Equal(HttpStatusCode.OK, jsonResp.StatusCode);
        var exportHash = Assert.Single(jsonResp.Headers.GetValues("X-Gst-Figures-Hash"));
        Assert.Equal(summaryHash, exportHash);
        Assert.Contains("GSTR1_", jsonResp.Content.Headers.ContentDisposition?.FileNameStar
            ?? jsonResp.Content.Headers.ContentDisposition?.FileName ?? string.Empty);
        var portalJson = JsonElement.Parse(await jsonResp.Content.ReadAsStringAsync());
        Assert.Equal("102026", portalJson.GetProperty("fp").GetString());
        Assert.Equal(1, portalJson.GetProperty("b2b").GetArrayLength());
        Assert.Equal(1, portalJson.GetProperty("b2cs").GetArrayLength());
        Assert.Equal(1, portalJson.GetProperty("cdnr").GetArrayLength());

        // 4) Excel export returns 9-sheet workbook with matching X-Gst-Figures-Hash.
        using var xlsxResp = await SendAsync(shop, HttpMethod.Get, "/api/gst-returns/gstr1/2026-10/gstr1/export?format=xlsx");
        Assert.Equal(HttpStatusCode.OK, xlsxResp.StatusCode);
        Assert.Equal(summaryHash, Assert.Single(xlsxResp.Headers.GetValues("X-Gst-Figures-Hash")));
        using (var wb = new XLWorkbook(await xlsxResp.Content.ReadAsStreamAsync()))
        {
            Assert.Equal(9, wb.Worksheets.Count);
            Assert.True(wb.Worksheets.Contains("b2b,sez,de"));
            Assert.True(wb.Worksheets.Contains("hsn(b2b)"));
            Assert.True(wb.Worksheets.Contains("hsn(b2c)"));
            Assert.True(wb.Worksheets.Contains("docs"));
        }

        // 5) Prepare with exported hash succeeds.
        using var prepareResp = await SendAsync(shop, HttpMethod.Post, "/api/gst-returns/gstr1/2026-10/prepare", new
        {
            expectedHash = exportHash,
            operationKey = $"prep-{Guid.NewGuid():N}",
        });
        var prepareBody = await prepareResp.Content.ReadAsStringAsync();
        Assert.True(prepareResp.StatusCode == HttpStatusCode.OK, prepareBody);

        // 6) Posting another sale in October changes figures -> File with stale hash refuses with FiguresChanged.
        Clock.Set(Utc(2026, 10, 28, 10, 0));
        await SellAsync(shop, stock);
        Clock.Set(Utc(2026, 11, 5, 10, 0));

        using var staleFile = await SendAsync(shop, HttpMethod.Post, "/api/gst-returns/gstr1/2026-10/file", new
        {
            expectedHash = exportHash,
            arn = ValidArn,
            filedOn = "2026-11-04",
            operationKey = $"file-stale-{Guid.NewGuid():N}",
        });
        Assert.Equal(HttpStatusCode.Conflict, staleFile.StatusCode);
        Assert.Equal("GstReturn.FiguresChanged", await ReadErrorCodeAsync(staleFile));

        await VerifyUpdatedFilingAsync(shop, stock, summaryHash);
    }

    private async Task<string> ReadOriginalSummaryHashAsync(Shop shop)
    {
        // Advance past October 2026 so period has ended.
        Clock.Set(Utc(2026, 11, 5, 10, 0));

        // 2) Summary returns populated sections, fp = 102026, non-draft, 64-char hash.
        var summary = await GetGstr1SummaryAsync(shop, "gstr1", "2026-10");
        Assert.Equal("Gstr1", summary.GetProperty("returnType").GetString());
        Assert.Equal("102026", summary.GetProperty("fp").GetString());
        Assert.Equal("Open", summary.GetProperty("status").GetString());
        Assert.False(summary.GetProperty("isDraft").GetBoolean());
        var summaryHash = summary.GetProperty("figuresHash").GetString()!;
        Assert.Equal(64, summaryHash.Length);
        Assert.Equal(1, summary.GetProperty("sectionCounts").GetProperty("b2b").GetInt32());
        Assert.Equal(1, summary.GetProperty("sectionCounts").GetProperty("b2cs").GetInt32());
        Assert.Equal(1, summary.GetProperty("sectionCounts").GetProperty("cdnr").GetInt32());
        Assert.True(summary.GetProperty("sectionCounts").GetProperty("hsnB2c").GetInt32() >= 1);
        Assert.True(summary.GetProperty("sectionCounts").GetProperty("docs").GetInt32() >= 2);
        return summaryHash;
    }

    private async Task VerifyUpdatedFilingAsync(Shop shop, Stock stock, string summaryHash)
    {
        // 7) Re-fetch summary, re-prepare, and file with fresh hash.
        var updatedSummary = await GetGstr1SummaryAsync(shop, "gstr1", "2026-10");
        var freshHash = updatedSummary.GetProperty("figuresHash").GetString()!;
        Assert.NotEqual(summaryHash, freshHash);

        using var rePrepare = await SendAsync(shop, HttpMethod.Post, "/api/gst-returns/gstr1/2026-10/prepare", new
        {
            expectedHash = freshHash,
            operationKey = $"reprep-{Guid.NewGuid():N}",
        });
        Assert.Equal(HttpStatusCode.OK, rePrepare.StatusCode);

        using var fileResp = await SendAsync(shop, HttpMethod.Post, "/api/gst-returns/gstr1/2026-10/file", new
        {
            expectedHash = freshHash,
            arn = ValidArn,
            filedOn = "2026-11-04",
            operationKey = $"file-{Guid.NewGuid():N}",
        });
        Assert.Equal(HttpStatusCode.OK, fileResp.StatusCode);

        // 8) Filed period serves immutable snapshot even after reopening Oct and recording a late sale.
        using var reopen = await SendAsync(shop, HttpMethod.Post, "/api/posting-periods/2026-10/reopen", new
        {
            reason = "Late bill entry",
            operationKey = $"reopen-{Guid.NewGuid():N}",
            acknowledgeFiledReturn = true,
        });
        Assert.Equal(HttpStatusCode.OK, reopen.StatusCode);

        Clock.Set(Utc(2026, 10, 29, 10, 0));
        await SellAsync(shop, stock);
        Clock.Set(Utc(2026, 11, 6, 10, 0));

        var filedSummary = await GetGstr1SummaryAsync(shop, "gstr1", "2026-10");
        Assert.Equal("Filed", filedSummary.GetProperty("status").GetString());
        Assert.Equal(ValidArn, filedSummary.GetProperty("arn").GetString());
        Assert.Equal(freshHash, filedSummary.GetProperty("figuresHash").GetString());
        Assert.False(filedSummary.GetProperty("isDraft").GetBoolean());
        Assert.Equal(0, filedSummary.GetProperty("checklist").GetArrayLength());

        using var filedExport = await SendAsync(shop, HttpMethod.Get, "/api/gst-returns/gstr1/2026-10/gstr1/export?format=json");
        Assert.Equal(HttpStatusCode.OK, filedExport.StatusCode);
        Assert.Equal(freshHash, Assert.Single(filedExport.Headers.GetValues("X-Gst-Figures-Hash")));
    }

    [Fact]
    public async Task SnapshotlessOfflineSale_SurfacesBlockingChecklist_AndRefusesPrepare()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        Clock.Set(Utc(2026, 10, 10, 10, 0));
        var leaseNumbers = await ReserveLeaseNumbersAsync(shop, 2);

        // OfflinePayload omits HSN so offline sync posts the sale without invoice_document (SnapshotlessSales).
        var payload = OfflinePayload("offline-no-hsn-1", leaseNumbers[0], stock, Utc(2026, 10, 10, 11, 0), shop.UserId);
        Clock.Set(Utc(2026, 10, 10, 12, 0));
        var syncResult = await OfflineSyncAsync(shop, payload);
        Assert.Equal("SyncedWithWarnings", syncResult.GetProperty("status").GetString());

        Clock.Set(Utc(2026, 11, 5, 10, 0));

        var summary = await GetGstr1SummaryAsync(shop, "gstr1", "2026-10");
        var checklist = summary.GetProperty("checklist").EnumerateArray().ToArray();
        var blockingItem = Assert.Single(checklist, c => c.GetProperty("code").GetString() == "SnapshotlessSales");
        Assert.Equal("Blocking", blockingItem.GetProperty("severity").GetString());
        Assert.Equal(1, blockingItem.GetProperty("count").GetInt32());

        var hash = summary.GetProperty("figuresHash").GetString()!;
        using var prepareResp = await SendAsync(shop, HttpMethod.Post, "/api/gst-returns/gstr1/2026-10/prepare", new
        {
            expectedHash = hash,
            operationKey = $"prep-blocked-{Guid.NewGuid():N}",
        });
        Assert.Equal(HttpStatusCode.Conflict, prepareResp.StatusCode);
        Assert.Equal("GstReturn.Gstr1BlockingIssues", await ReadErrorCodeAsync(prepareResp));
    }

    [Fact]
    public async Task Gstr1Endpoints_EnforceTenantIsolationAndRegularTaxRegime()
    {
        using var shopA = await OpenShopAsync();
        var stockA = await StockAsync(shopA);
        using var shopB = await OpenShopAsync();
        using var compShop = await OpenShopAsync();
        Clock.Set(Utc(2026, 10, 10, 10, 0));
        await SellAsync(shopA, stockA);

        Clock.Set(Utc(2026, 11, 5, 10, 0));

        // Shop B sees zero outward supplies from Shop A.
        var summaryB = await GetGstr1SummaryAsync(shopB, "gstr1", "2026-10");
        Assert.Equal(0, summaryB.GetProperty("totals").GetProperty("documentCount").GetInt32());
        Assert.Equal(0m, summaryB.GetProperty("totals").GetProperty("taxableValue").GetDecimal());

        // Composition shop is refused with GstReturn.NotRegularTaxpayer.
        using var declareComp = await SendAsync(compShop, HttpMethod.Put, $"/api/shops/{compShop.ShopId}/tax-profile", new
        {
            legalName = "Comp Shop Legal",
            stateCode = "29",
            taxRegime = "Composition",
            gstNumber = TestTaxProfile.NewGstin(),
            invoiceSeriesCode = "A",
            eInvoiceStatus = "BelowThreshold",
        });
        var compDeclareBody = await declareComp.Content.ReadAsStringAsync();
        Assert.True(declareComp.StatusCode == HttpStatusCode.OK, compDeclareBody);

        using var compResp = await SendAsync(compShop, HttpMethod.Get, "/api/gst-returns/gstr1/2026-10/gstr1");
        Assert.Equal(HttpStatusCode.Conflict, compResp.StatusCode);
        Assert.Equal("GstReturn.NotRegularTaxpayer", await ReadErrorCodeAsync(compResp));
    }

    [Fact]
    public async Task NonGstLineWithoutHsn_DoesNotTriggerMissingHsnBlocker_AndAllowsPrepare()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 10, 5, 10, 0));

        var (nonGstItemId, nonGstBatchId, nonGstBarcode) = await AddZeroTaxStockAsync(shop, "Non-GST Goods", null, "NonGst");
        var (exemptItemId, exemptBatchId, exemptBarcode) = await AddZeroTaxStockAsync(shop, "Exempt Goods", "100290", "Exempt");
        Assert.NotEqual(Guid.Empty, nonGstItemId);
        Assert.NotEqual(Guid.Empty, exemptItemId);

        using var saleResp = await SendAsync(shop, HttpMethod.Post, "/api/sales", new
        {
            idempotencyKey = Guid.NewGuid().ToString(),
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 400m,
            dueAmount = 0m,
            items = new object[]
            {
                new
                {
                    barcode = nonGstBarcode,
                    batchNumber = "B-001",
                    itemName = "Non-GST Goods",
                    quantity = 1m,
                    costPrice = 100m,
                    salesPrice = 200m,
                    mrp = 200m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = nonGstBatchId,
                },
                new
                {
                    barcode = exemptBarcode,
                    batchNumber = "B-001",
                    itemName = "Exempt Goods",
                    quantity = 1m,
                    costPrice = 100m,
                    salesPrice = 200m,
                    mrp = 200m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = exemptBatchId,
                },
            },
        });
        var saleBody = await saleResp.Content.ReadAsStringAsync();
        Assert.True(saleResp.StatusCode == HttpStatusCode.Created, saleBody);

        Clock.Set(Utc(2026, 11, 5, 10, 0));

        var summary = await GetGstr1SummaryAsync(shop, "gstr1", "2026-10");
        Assert.False(summary.GetProperty("isDraft").GetBoolean());
        Assert.DoesNotContain(
            summary.GetProperty("checklist").EnumerateArray(),
            c => c.GetProperty("code").GetString() == "MissingHsn");
        var exemp = Assert.Single(summary.GetProperty("sections").GetProperty("exemp").EnumerateArray());
        Assert.Equal(200m, exemp.GetProperty("exempt").GetDecimal());
        Assert.Equal(200m, exemp.GetProperty("nonGst").GetDecimal());

        using var prepareResp = await SendAsync(shop, HttpMethod.Post, "/api/gst-returns/gstr1/2026-10/prepare", new
        {
            expectedHash = summary.GetProperty("figuresHash").GetString()!,
            operationKey = $"prep-nongst-{Guid.NewGuid():N}",
        });
        var prepareBody = await prepareResp.Content.ReadAsStringAsync();
        Assert.True(prepareResp.StatusCode == HttpStatusCode.OK, prepareBody);
    }

    private static async Task<(Guid ItemId, Guid BatchId, string Barcode)> AddZeroTaxStockAsync(
        Shop shop,
        string name,
        string? hsnCode,
        string supplyClass)
    {
        var barcode = $"NG-{Guid.NewGuid():N}"[..16];
        using var inbound = await SendAsync(shop, HttpMethod.Post, "/api/inventory/inbound", new
        {
            itemName = name,
            barcode,
            batchNumber = "B-001",
            hsnCode = hsnCode ?? "1006",
            uom = "pcs",
            quantity = 5m,
            totalPurchaseCost = 500m,
            mrp = 200m,
            salesPrice = 200m,
        });
        var inboundBody = await inbound.Content.ReadAsStringAsync();
        Assert.True(inbound.IsSuccessStatusCode, inboundBody);
        var inboundJson = JsonElement.Parse(inboundBody);
        var itemId = inboundJson.GetProperty("itemId").GetGuid();
        var batchId = inboundJson.GetProperty("inventoryBatchId").GetGuid();

        using var patch = await SendAsync(shop, HttpMethod.Patch, $"/api/items/{itemId}", new
        {
            name,
            barcode,
            description = (string?)null,
            uom = "pcs",
            hsnCode,
            defaultTaxRatePercent = 0m,
            supplyClass,
        });
        var patchBody = await patch.Content.ReadAsStringAsync();
        Assert.True(patch.IsSuccessStatusCode, patchBody);
        return (itemId, batchId, barcode);
    }

    [Fact]
    public async Task LeaseExpiringJustAfterIstMidnight_IsReportedInTheNewMonthsDocumentSummary()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 25, 10, 0));
        await ReserveLeaseNumbersAsync(shop, 1);

        // 2026-11-30T20:00Z is 01:30 IST on 1 December, so the unused numbers belong to December's Table 13.
        await SetLeaseExpiryAsync(shop, Utc(2026, 11, 30, 20, 0));
        Clock.Set(Utc(2026, 12, 5, 10, 0));

        var november = await GetGstr1SummaryAsync(shop, "gstr1", "2026-11");
        var december = await GetGstr1SummaryAsync(shop, "gstr1", "2026-12");

        Assert.Equal(0, november.GetProperty("sectionCounts").GetProperty("docs").GetInt32());
        Assert.Equal(1, december.GetProperty("sectionCounts").GetProperty("docs").GetInt32());
    }

    private async Task SetLeaseExpiryAsync(Shop shop, DateTimeOffset expiresAt)
    {
        await using var connection = new Npgsql.NpgsqlConnection(_factory.MigratorConnectionString);
        await connection.OpenAsync();
        await using var scope = new Npgsql.NpgsqlCommand("SELECT set_config('app.active_shop_id', @shop, false)", connection);
        scope.Parameters.AddWithValue("shop", shop.ShopId.ToString("D"));
        await scope.ExecuteNonQueryAsync();
        await using var update = new Npgsql.NpgsqlCommand(
            "UPDATE invoice_leases SET expires_at = @at WHERE shop_id = @shop", connection);
        update.Parameters.AddWithValue("at", expiresAt);
        update.Parameters.AddWithValue("shop", shop.ShopId);
        Assert.Equal(1, await update.ExecuteNonQueryAsync());
    }

    private static async Task<JsonElement> GetGstr1SummaryAsync(Shop shop, string slug, string period)
    {
        using var response = await SendAsync(shop, HttpMethod.Get, $"/api/gst-returns/{slug}/{period}/gstr1");
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        return JsonElement.Parse(content).Clone();
    }

    private static async Task<Guid> AddRegisteredCustomerAsync(Shop shop)
    {
        var buyerGstin = TestTaxProfile.NewGstin();
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/customers", new
        {
            name = "B2B Buyer Ltd",
            phoneNumber = $"+91{Random.Shared.NextInt64(7_000_000_000, 9_999_999_999)}",
            address = "10 Residency Road",
            gstin = buyerGstin,
            stateCode = buyerGstin[..2],
            isActive = true,
            creditLimit = 1_000_000m,
            creditPolicyMode = "Enforced",
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, content);
        return JsonElement.Parse(content).GetProperty("customerId").GetGuid();
    }

    private static async Task<string[]> ReserveLeaseNumbersAsync(Shop shop, int count)
    {
        using var reserved = await SendAsync(shop, HttpMethod.Post, "/api/sales/invoice-leases/reserve", new
        {
            deviceId = "till-1",
            blockSize = Math.Max(count, 25),
        });
        var body = await reserved.Content.ReadAsStringAsync();
        Assert.True(reserved.IsSuccessStatusCode, body);
        var lease = JsonElement.Parse(body);
        var prefix = lease.GetProperty("prefix").GetString()!;
        var start = lease.GetProperty("rangeStart").GetInt32();
        var padding = lease.GetProperty("numberPadding").GetInt32();
        return Enumerable.Range(0, count)
            .Select(i => $"{prefix}{(start + i).ToString($"D{padding}", CultureInfo.InvariantCulture)}")
            .ToArray();
    }

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("code", out var code))
        {
            return code.GetString();
        }

        if (doc.RootElement.TryGetProperty("title", out var title))
        {
            return title.GetString();
        }

        return body;
    }
}
