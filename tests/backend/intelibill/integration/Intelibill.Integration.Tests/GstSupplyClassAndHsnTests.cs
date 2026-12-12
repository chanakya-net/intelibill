using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class GstSupplyClassAndHsnTests(PostgreSqlTestFixture fixture)
    : SalesControllerTestBase(fixture)
{
    [Fact]
    public async Task OnlineSale_RefusesHsnMismatch_AndDefaultsBlankHsnFromItemMasterWithV3Snapshot()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(client, ownerToken, barcode, "B-8471", 10m, hsnCode: "8471");
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        using var mismatchResponse = await RecordSaleAsync(client, ownerToken, barcode, batchId, clientHsn: "9999");
        Assert.Equal(HttpStatusCode.Conflict, mismatchResponse.StatusCode);
        var mismatchBody = await mismatchResponse.Content.ReadAsStringAsync();
        Assert.Contains("Sale.HsnCodeMismatch", mismatchBody, StringComparison.Ordinal);

        using var okResponse = await RecordSaleAsync(client, ownerToken, barcode, batchId, clientHsn: null);
        Assert.Equal(HttpStatusCode.Created, okResponse.StatusCode);
        var sale = await okResponse.Content.ReadFromJsonAsync<JsonElement>();
        var document = sale.GetProperty("document");
        Assert.Equal(3, document.GetProperty("version").GetInt32());

        var line = Assert.Single(document.GetProperty("lines").EnumerateArray());
        Assert.Equal("8471", line.GetProperty("hsnOrSac").GetString());
        Assert.Equal("Taxable", line.GetProperty("supplyClass").GetString());
        Assert.NotEqual(Guid.Empty, line.GetProperty("saleItemId").GetGuid());
    }

    [Fact]
    public async Task OfflineSync_KeepsPrintedHsnWithWarning_AndOpensDocumentReviewWhenDeviceHsnMissing()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(client, ownerToken, barcode, "B-OFF-1", 10m, hsnCode: "8471");
        var itemId = inbound.GetProperty("itemId").GetGuid();
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        var lease = await ReserveInvoiceLeaseAsync(client, ownerToken, deviceId: "device-hsn-1");
        var prefix = lease.GetProperty("prefix").GetString()!;
        var padding = lease.GetProperty("numberPadding").GetInt32();
        var start = lease.GetProperty("rangeStart").GetInt32();

        await PatchItemAsync(client, ownerToken, itemId, barcode, hsnCode: "847130", supplyClass: "Taxable", taxRate: 18m);

        var inv1 = FormatInvoiceNumber(prefix, start, padding);
        var inv2 = FormatInvoiceNumber(prefix, start + 1, padding);
        var soldAt = DateTimeOffset.UtcNow;

        using var sync1 = await PostOfflineSyncAsync(client, ownerToken, "device-hsn-1", inv1, soldAt, barcode, batchId, "8471");
        sync1.EnsureSuccessStatusCode();
        var body1 = await sync1.Content.ReadFromJsonAsync<JsonElement>();
        var result1 = Assert.Single(body1.GetProperty("results").EnumerateArray());
        Assert.Equal("SyncedWithWarnings", result1.GetProperty("status").GetString());
        var warnings = result1.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()).ToList();
        Assert.Contains("HSN on device differs from item master", warnings);

        var sale1Id = result1.GetProperty("saleId").GetGuid();
        var detail1 = await GetSaleDetailAsync(client, ownerToken, sale1Id);
        var docLine1 = Assert.Single(detail1.GetProperty("document").GetProperty("lines").EnumerateArray());
        Assert.Equal("8471", docLine1.GetProperty("hsnOrSac").GetString());

        using var sync2 = await PostOfflineSyncAsync(client, ownerToken, "device-hsn-1", inv2, soldAt, barcode, batchId, null);
        sync2.EnsureSuccessStatusCode();
        var body2 = await sync2.Content.ReadFromJsonAsync<JsonElement>();
        var result2 = Assert.Single(body2.GetProperty("results").EnumerateArray());
        Assert.Equal("SyncedWithWarnings", result2.GetProperty("status").GetString());
        var sale2Id = result2.GetProperty("saleId").GetGuid();

        var detail2 = await GetSaleDetailAsync(client, ownerToken, sale2Id);
        Assert.Equal(JsonValueKind.Null, detail2.GetProperty("document").ValueKind);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var reviewCase = await db.ReconciliationIssues.SingleOrDefaultAsync(
            c => c.SaleId == sale2Id && c.IssueType == ReconciliationIssueType.DocumentReview);
        Assert.NotNull(reviewCase);
    }

    [Fact]
    public async Task ReserveInvoiceLease_FreezesTurnoverBandFromActiveGstFilingProfile()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        await SetAboveFiveCroreProfileAsync(client, ownerToken);

        var lease = await ReserveInvoiceLeaseAsync(client, ownerToken, deviceId: "device-aato-1");
        var leaseId = lease.GetProperty("leaseId").GetGuid();
        Assert.Equal("AboveFiveCrore", lease.GetProperty("sellerProfile").GetProperty("turnoverBand").GetString());

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var stored = await db.InvoiceLeases.SingleAsync(l => l.Id == leaseId);
        Assert.NotNull(stored.SellerProfile);
        Assert.Equal(AggregateTurnoverBand.AboveFiveCrore, stored.SellerProfile.TurnoverBand);
    }

    [Fact]
    public async Task GetItems_GstGapFiltersAndCounts_IncludeZeroRateBatches_AndRespectTenantRls()
    {
        using var client = CreateClient();
        var tokenA = await RegisterAsync(client);
        var shopAToken = await CreateShopAsync(client, tokenA);

        await AddInventoryAsync(
            client,
            shopAToken,
            UniqueBarcode(),
            "B-NOHSN",
            5m,
            hsnCode: null,
            taxRatePercent: 18m,
            itemName: "Item No Hsn");
        await AddInventoryAsync(
            client,
            shopAToken,
            UniqueBarcode(),
            "B-ZERO",
            5m,
            hsnCode: "1006",
            taxRatePercent: 0m,
            itemName: "Item Zero Rate");
        var exemptBar = UniqueBarcode();
        var exemptInbound = await AddInventoryAsync(
            client, shopAToken, exemptBar, "B-EXEMPT", 5m, hsnCode: "1006", taxRatePercent: 0m, itemName: "Item Exempt");
        var exemptId = exemptInbound.GetProperty("itemId").GetGuid();
        await PatchItemAsync(
            client,
            shopAToken,
            exemptId,
            exemptBar,
            hsnCode: "1006",
            supplyClass: "Exempt",
            taxRate: 0m,
            name: "Item Exempt");

        var tokenB = await RegisterAsync(client);
        var shopBToken = await CreateShopAsync(client, tokenB);
        await AddInventoryAsync(
            client,
            shopBToken,
            UniqueBarcode(),
            "B-OTHER",
            5m,
            hsnCode: null,
            taxRatePercent: 0m,
            itemName: "Shop B Item");

        var classRequired = await GetItemsAsync(client, shopAToken, "ClassRequired");
        var gaps = classRequired.GetProperty("gstGaps");
        Assert.Equal(1, gaps.GetProperty("missingHsn").GetInt32());
        Assert.Equal(0, gaps.GetProperty("shortHsn").GetInt32());
        Assert.Equal(1, gaps.GetProperty("classRequired").GetInt32());
        var listed = classRequired.GetProperty("items").EnumerateArray().ToList();
        var listedItem = Assert.Single(listed);
        Assert.Equal("1006", listedItem.GetProperty("hsnCode").GetString());
        Assert.DoesNotContain(listed, i => i.GetProperty("id").GetGuid() == exemptId);

        var missing = await GetItemsAsync(client, shopAToken, "MissingHsn");
        Assert.Single(missing.GetProperty("items").EnumerateArray());

        var shopBAll = await GetItemsAsync(client, shopBToken, "ClassRequired");
        Assert.Equal(1, shopBAll.GetProperty("gstGaps").GetProperty("missingHsn").GetInt32());
        Assert.Equal(1, shopBAll.GetProperty("gstGaps").GetProperty("classRequired").GetInt32());
    }

    [Fact]
    public async Task GetItems_CountsRepeatedShortCodesOncePerItemAcrossBatches()
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var barcode = UniqueBarcode();
        await AddInventoryAsync(client, token, barcode, "LOT-A", 3m, hsnCode: "1006", taxRatePercent: 0m, itemName: "Rice");
        await AddInventoryAsync(client, token, barcode, "LOT-B", 2m, hsnCode: "1006", taxRatePercent: 0m, itemName: "Rice");
        await AddInventoryAsync(client, token, UniqueBarcode(), "LOT-C", 1m, hsnCode: "1006", taxRatePercent: 18m, itemName: "Rice bag");
        await AddInventoryAsync(client, token, UniqueBarcode(), "LOT-D", 1m, hsnCode: "100610", taxRatePercent: 18m, itemName: "Paddy");

        var before = await GetItemsAsync(client, token, "ShortHsn");
        Assert.Equal(0, before.GetProperty("gstGaps").GetProperty("shortHsn").GetInt32());
        await SetAboveFiveCroreProfileAsync(client, token);

        var after = await GetItemsAsync(client, token, "ShortHsn");

        Assert.Equal(2, after.GetProperty("totalCount").GetInt32());
        Assert.Equal(3, after.GetProperty("summary").GetProperty("totalItems").GetInt32());
        var gaps = after.GetProperty("gstGaps");
        Assert.Equal(0, gaps.GetProperty("missingHsn").GetInt32());
        Assert.Equal(2, gaps.GetProperty("shortHsn").GetInt32());
        Assert.Equal(1, gaps.GetProperty("classRequired").GetInt32());
    }

    private static async Task SetAboveFiveCroreProfileAsync(HttpClient client, string ownerToken)
    {
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);

        var today = BusinessDates.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);

        using var put = new HttpRequestMessage(HttpMethod.Put, $"/api/shops/{shopId}/gst-filing-profile");
        put.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        put.Content = JsonContent.Create(new
        {
            effectiveFrom = monthStart,
            filingFrequency = "Monthly",
            turnoverBand = "AboveFiveCrore",
            registrationDate = monthStart.AddMonths(-6),
            expectedRevision = 0,
            reason = "Turnover crossed 5 Cr",
        });
        var putResp = await client.SendAsync(put);
        Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);
    }

    private static async Task<HttpResponseMessage> RecordSaleAsync(
        HttpClient client, string token, string barcode, Guid batchId, string? clientHsn)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            idempotencyKey = Guid.NewGuid().ToString("N"),
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 118m,
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-8471",
                    itemName = "Test Item",
                    quantity = 1m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                    hsnCode = clientHsn,
                },
            },
        });
        return await client.SendAsync(request);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task PatchItemAsync(
        HttpClient client,
        string token,
        Guid itemId,
        string barcode,
        string? hsnCode,
        string supplyClass,
        decimal taxRate,
        string name = "Test Item")
#pragma warning restore IB1004
    {
        using var req = new HttpRequestMessage(HttpMethod.Patch, $"/api/items/{itemId}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Content = JsonContent.Create(new
        {
            name,
            barcode,
            description = (string?)null,
            uom = "kg",
            hsnCode,
            defaultTaxRatePercent = taxRate,
            supplyClass,
        });
        var resp = await client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task<HttpResponseMessage> PostOfflineSyncAsync(
        HttpClient client,
        string token,
        string deviceId,
        string invoiceNumber,
        DateTimeOffset soldAt,
        string barcode,
        Guid batchId,
        string? deviceHsn)
#pragma warning restore IB1004
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/sales/offline-sync");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Content = JsonContent.Create(new
        {
            deviceId,
            sales = new[]
            {
                new
                {
                    clientSaleId = $"offline-{Guid.NewGuid():N}",
                    invoiceNumber,
                    soldAt,
                    paymentMethod = (int)PaymentMethod.Cash,
                    paidAmount = 118m,
                    dueAmount = 0m,
                    subtotalBeforeDiscount = 100m,
                    totalBeforeDiscount = 118m,
                    totalDiscountAmount = 0m,
                    totalTaxAmount = 18m,
                    totalAmount = 118m,
                    saleDiscountOverrideType = (int)InstantDiscountType.None,
                    saleDiscountOverrideValue = 0m,
                    calculationVersion = 1,
                    issuedByUserId = OfflineIssuer.Of(token),
                    items = new[]
                    {
                        new
                        {
                            barcode,
                            batchNumber = "B-OFF-1",
                            itemName = "Test Item",
                            hsnCode = deviceHsn,
                            quantity = 1m,
                            costPrice = 80m,
                            salesPrice = 100m,
                            mrp = 120m,
                            taxRatePercent = 18m,
                            isPriceIncludingTax = false,
                            inventoryBatchId = batchId,
                            preTaxAmountBeforeDiscount = 100m,
                            itemDiscountAmount = 0m,
                            saleDiscountAmount = 0m,
                            taxableAmount = 100m,
                            taxAmount = 18m,
                            totalAmount = 118m,
                            itemDiscountOverrideType = (int)InstantDiscountType.None,
                            itemDiscountOverrideValue = 0m,
                        },
                    },
                },
            },
        });
        return await client.SendAsync(req);
    }

    private static async Task<JsonElement> GetSaleDetailAsync(HttpClient client, string token, Guid saleId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/sales/{saleId}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var resp = await client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> GetItemsAsync(HttpClient client, string token, string gstGap)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/items?gstGap={gstGap}&pageNumber=1&pageSize=20");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var resp = await client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<JsonElement>();
    }
}
