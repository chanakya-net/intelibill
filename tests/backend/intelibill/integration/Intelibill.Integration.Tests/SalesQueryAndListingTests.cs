using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class SalesQueryAndListingTests(PostgreSqlTestFixture fixture) : SalesControllerTestBase(fixture)
{
    [Fact]
    public async Task GetSales_ReturnsRecordedSales()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "List Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 118m,
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-001",
                    itemName = "Test Item",
                    quantity = 1m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                },
            },
        });
        var saleResponse = await client.SendAsync(saleRequest);
        Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);

        using var listRequest = new HttpRequestMessage(HttpMethod.Get, "/api/sales");
        listRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var listResponse = await client.SendAsync(listRequest);

        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var listBody = await listResponse.Content.ReadFromJsonAsync<JsonElement>();
        var sales = listBody.GetProperty("items").EnumerateArray().ToList();
        Assert.NotEmpty(sales);
        Assert.Contains(sales, s => s.GetProperty("customerName").GetString() == "List Customer");
        Assert.True(listBody.TryGetProperty("totalCount", out _));
        Assert.Equal(1, listBody.GetProperty("pageNumber").GetInt32());
        Assert.Equal(20, listBody.GetProperty("pageSize").GetInt32());
        Assert.True(listBody.TryGetProperty("summary", out _));
    }

    [Fact]
    public async Task GetSales_DefaultDateRange_ExcludesOlderSales()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var lease = await ReserveInvoiceLeaseAsync(client, ownerToken, deviceId: "device-filter");
        var prefix = lease.GetProperty("prefix").GetString()!;
        var padding = lease.GetProperty("numberPadding").GetInt32();
        var startNumber = lease.GetProperty("rangeStart").GetInt32();

        var oldInvoice = FormatInvoiceNumber(prefix, startNumber, padding);
        var recentInvoice = FormatInvoiceNumber(prefix, startNumber + 1, padding);

        // A claim earlier than the lease is held for review, so the old sale is synced now and backdated in place.
        var oldSaleId = await SyncOfflineSaleAsync(
            client,
            ownerToken,
            deviceId: "device-filter",
            invoiceNumber: oldInvoice,
            soldAt: DateTimeOffset.UtcNow,
            barcode,
            batchId);
        await BackdateSaleAsync(oldSaleId, DateTimeOffset.UtcNow.AddDays(-40));

        await SyncOfflineSaleAsync(
            client,
            ownerToken,
            deviceId: "device-filter",
            invoiceNumber: recentInvoice,
            soldAt: DateTimeOffset.UtcNow,
            barcode,
            batchId);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var items = body.GetProperty("items").EnumerateArray().ToList();

        Assert.DoesNotContain(items, s => s.GetProperty("invoiceNumber").GetString() == oldInvoice);
        Assert.Contains(items, s => s.GetProperty("invoiceNumber").GetString() == recentInvoice);
        Assert.Equal(1, body.GetProperty("summary").GetProperty("invoiceCount").GetInt32());
    }

    [Fact]
    public async Task GetSales_Summary_IgnoresSearchAndStatus()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var lease = await ReserveInvoiceLeaseAsync(client, ownerToken, deviceId: "device-summary");
        var prefix = lease.GetProperty("prefix").GetString()!;
        var padding = lease.GetProperty("numberPadding").GetInt32();
        var startNumber = lease.GetProperty("rangeStart").GetInt32();

        var invoiceA = FormatInvoiceNumber(prefix, startNumber, padding);
        var invoiceB = FormatInvoiceNumber(prefix, startNumber + 1, padding);

        await SyncOfflineSaleAsync(
            client,
            ownerToken,
            deviceId: "device-summary",
            invoiceNumber: invoiceA,
            soldAt: DateTimeOffset.UtcNow,
            barcode,
            batchId);

        var saleBId = await SyncOfflineSaleAsync(
            client,
            ownerToken,
            deviceId: "device-summary",
            invoiceNumber: invoiceB,
            soldAt: DateTimeOffset.UtcNow,
            barcode,
            batchId);

        await RecordSimpleReturnAsync(client, ownerToken, saleBId, refundAmount: 118m);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales?search=does-not-match&status=returned");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Empty(body.GetProperty("items").EnumerateArray());
        Assert.Equal(2, body.GetProperty("summary").GetProperty("invoiceCount").GetInt32());
        Assert.Equal(118m, body.GetProperty("summary").GetProperty("refundAmount").GetDecimal());
        Assert.Equal(118m, body.GetProperty("summary").GetProperty("periodSales").GetDecimal());
    }

    [Fact]
    public async Task GetSales_ItemsIncludeStatusAndRefundFields()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var saleId = await RecordSaleAsync(client, ownerToken, barcode, batchId, paidAmount: 118m, dueAmount: 0m);
        await RecordSimpleReturnAsync(client, ownerToken, saleId, refundAmount: 118m);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var sale = body.GetProperty("items").EnumerateArray()
            .First(s => s.GetProperty("saleId").GetGuid() == saleId);

        Assert.Equal("refunded", sale.GetProperty("status").GetString());
        Assert.Equal(118m, sale.GetProperty("refundAmount").GetDecimal());
        Assert.True(sale.TryGetProperty("dueReductionAmount", out _));
    }

    [Fact]
    public async Task GetSales_StatusFilter_Paid_ReturnsOnlyPaidSales()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var paidSaleId = await RecordSaleAsync(client, ownerToken, barcode, batchId, paidAmount: 118m, dueAmount: 0m);
        var partialSaleId = await RecordSaleAsync(client, ownerToken, barcode, batchId, paidAmount: 0m, dueAmount: 118m);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales?status=paid");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var items = body.GetProperty("items").EnumerateArray().ToList();

        Assert.Contains(items, s => s.GetProperty("saleId").GetGuid() == paidSaleId);
        Assert.DoesNotContain(items, s => s.GetProperty("saleId").GetGuid() == partialSaleId);
        Assert.All(items, s => Assert.Equal("paid", s.GetProperty("status").GetString()));
        Assert.Equal(body.GetProperty("items").GetArrayLength(), body.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task GetSales_StatusFilter_PartiallyPaid_ReturnsOnlyPartialSales()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var paidSaleId = await RecordSaleAsync(client, ownerToken, barcode, batchId, paidAmount: 118m, dueAmount: 0m);
        var partialSaleId = await RecordSaleAsync(client, ownerToken, barcode, batchId, paidAmount: 0m, dueAmount: 118m);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales?status=partiallyPaid");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var items = body.GetProperty("items").EnumerateArray().ToList();

        Assert.Contains(items, s => s.GetProperty("saleId").GetGuid() == partialSaleId);
        Assert.DoesNotContain(items, s => s.GetProperty("saleId").GetGuid() == paidSaleId);
        Assert.All(items, s => Assert.Equal("partiallyPaid", s.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task GetSales_StatusFilter_Refunded_ReturnsOnlyRefundedSales()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var paidSaleId = await RecordSaleAsync(client, ownerToken, barcode, batchId, paidAmount: 118m, dueAmount: 0m);
        var refundedSaleId = await RecordSaleAsync(client, ownerToken, barcode, batchId, paidAmount: 118m, dueAmount: 0m);
        await RecordSimpleReturnAsync(client, ownerToken, refundedSaleId, refundAmount: 118m);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales?status=refunded");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var items = body.GetProperty("items").EnumerateArray().ToList();

        Assert.Contains(items, s => s.GetProperty("saleId").GetGuid() == refundedSaleId);
        Assert.DoesNotContain(items, s => s.GetProperty("saleId").GetGuid() == paidSaleId);
        Assert.All(items, s => Assert.Equal("refunded", s.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task GetSales_StatusFilter_Unknown_ReturnsOnlyUnknownSales()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var unknownSaleId = await RecordSaleAsync(
            client,
            ownerToken,
            barcode,
            batchId,
            paidAmount: 118m,
            dueAmount: 0m,
            customerName: "Unknown Status Customer",
            customerPhone: "909000000001");
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var rowsUpdated = await db.Database.ExecuteSqlAsync(
                $"""
                UPDATE sales
                SET due_amount = -20.00
                WHERE id = {unknownSaleId}
                """);
            Assert.Equal(1, rowsUpdated);
        }

        var paidSaleId = await RecordSaleAsync(
            client,
            ownerToken,
            barcode,
            batchId,
            paidAmount: 118m,
            dueAmount: 0m,
            customerName: "Paid Status Customer",
            customerPhone: "909000000002");

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales?status=unknown");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var items = body.GetProperty("items").EnumerateArray().ToList();

        Assert.Equal(1, body.GetProperty("totalCount").GetInt32());
        Assert.Single(items);
        Assert.Contains(items, s => s.GetProperty("saleId").GetGuid() == unknownSaleId);
        Assert.DoesNotContain(items, s => s.GetProperty("saleId").GetGuid() == paidSaleId);
        Assert.All(items, s => Assert.Equal("unknown", s.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task GetSales_InvalidStatus_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales?status=bogusStatus");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetSales_Search_ByReturnNumber_ReturnsMatchingSale()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var saleId = await RecordSaleAsync(client, ownerToken, barcode, batchId, paidAmount: 118m, dueAmount: 0m);
        await RecordSimpleReturnAsync(client, ownerToken, saleId, refundAmount: 118m);

        // fetch the return number from GET /api/sales?status=refunded
        using var listRequest = new HttpRequestMessage(HttpMethod.Get, "/api/sales?status=refunded");
        listRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var listResponse = await client.SendAsync(listRequest);
        listResponse.EnsureSuccessStatusCode();
        var listBody = await listResponse.Content.ReadFromJsonAsync<JsonElement>();
        var returnNumbers = listBody.GetProperty("items").EnumerateArray()
            .First(s => s.GetProperty("saleId").GetGuid() == saleId)
            .GetProperty("returnNumbers").EnumerateArray()
            .Select(x => x.GetString()!)
            .ToList();
        Assert.NotEmpty(returnNumbers);
        var returnNumber = returnNumbers[0];

        using var searchRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/sales?search={returnNumber}");
        searchRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var searchResponse = await client.SendAsync(searchRequest);

        Assert.Equal(HttpStatusCode.OK, searchResponse.StatusCode);
        var searchBody = await searchResponse.Content.ReadFromJsonAsync<JsonElement>();
        var searchItems = searchBody.GetProperty("items").EnumerateArray().ToList();

        Assert.Contains(searchItems, s => s.GetProperty("saleId").GetGuid() == saleId);
    }

    [Fact]
    public async Task GetSales_Search_ByInvoiceNumber_ReturnsMatchingSale()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var matchingSaleId = await RecordSaleAsync(
            client,
            ownerToken,
            barcode,
            batchId,
            paidAmount: 118m,
            dueAmount: 0m,
            customerName: "Invoice Search Customer",
            customerPhone: "918000000001");
        await RecordSaleAsync(
            client,
            ownerToken,
            barcode,
            batchId,
            paidAmount: 118m,
            dueAmount: 0m,
            customerName: "Invoice Other Customer",
            customerPhone: "918000000002");

        using var listRequest = new HttpRequestMessage(HttpMethod.Get, "/api/sales");
        listRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var listResponse = await client.SendAsync(listRequest);
        listResponse.EnsureSuccessStatusCode();
        var listBody = await listResponse.Content.ReadFromJsonAsync<JsonElement>();
        var invoiceNumber = listBody.GetProperty("items").EnumerateArray()
            .First(s => s.GetProperty("saleId").GetGuid() == matchingSaleId)
            .GetProperty("invoiceNumber")
            .GetString()!;
        Assert.NotEmpty(invoiceNumber);

        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/sales?search={invoiceNumber}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var items = body.GetProperty("items").EnumerateArray().ToList();

        Assert.Contains(items, s => s.GetProperty("saleId").GetGuid() == matchingSaleId);
        Assert.Single(items);
    }

    [Fact]
    public async Task GetSales_Search_ByCustomerName_ReturnsMatchingSale()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var matchingSaleId = await RecordSaleAsync(
            client,
            ownerToken,
            barcode,
            batchId,
            paidAmount: 118m,
            dueAmount: 0m,
            customerName: "CustomerSearchTarget",
            customerPhone: "917000000001");
        await RecordSaleAsync(
            client,
            ownerToken,
            barcode,
            batchId,
            paidAmount: 118m,
            dueAmount: 0m,
            customerName: "CustomerSearchOther",
            customerPhone: "917000000002");

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales?search=CustomerSearchTarget");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var items = body.GetProperty("items").EnumerateArray().ToList();

        Assert.Contains(items, s => s.GetProperty("saleId").GetGuid() == matchingSaleId);
        Assert.Single(items);
    }

    [Fact]
    public async Task GetSales_Search_ByCustomerPhone_ReturnsMatchingSale()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var matchingSaleId = await RecordSaleAsync(
            client,
            ownerToken,
            barcode,
            batchId,
            paidAmount: 118m,
            dueAmount: 0m,
            customerName: "PhoneSearchTarget",
            customerPhone: "900000000001");
        await RecordSaleAsync(
            client,
            ownerToken,
            barcode,
            batchId,
            paidAmount: 118m,
            dueAmount: 0m,
            customerName: "PhoneSearchOther",
            customerPhone: "900000000002");

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales?search=900000000001");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var items = body.GetProperty("items").EnumerateArray().ToList();

        Assert.Contains(items, s => s.GetProperty("saleId").GetGuid() == matchingSaleId);
        Assert.Single(items);
    }

    [Fact]
    public async Task GetSales_Search_ByAmount_ReturnsMatchingSale()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var saleId = await RecordSaleAsync(client, ownerToken, barcode, batchId, paidAmount: 118m, dueAmount: 0m);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales?search=118");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var items = body.GetProperty("items").EnumerateArray().ToList();

        Assert.Contains(items, s => s.GetProperty("saleId").GetGuid() == saleId);
    }

    [Fact]
    public async Task GetSales_Pagination_IsStableAndCapsPageSize()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var lease = await ReserveInvoiceLeaseAsync(client, ownerToken, deviceId: "device-page");
        var prefix = lease.GetProperty("prefix").GetString()!;
        var padding = lease.GetProperty("numberPadding").GetInt32();
        var startNumber = lease.GetProperty("rangeStart").GetInt32();

        for (var i = 0; i < 5; i++)
        {
            var invoice = FormatInvoiceNumber(prefix, startNumber + i, padding);
            await SyncOfflineSaleAsync(
                client,
                ownerToken,
                deviceId: "device-page",
                invoiceNumber: invoice,
                soldAt: DateTimeOffset.UtcNow,
                barcode,
                batchId);
        }

        using var request1 = new HttpRequestMessage(HttpMethod.Get, "/api/sales?page=1&pageSize=2");
        request1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response1 = await client.SendAsync(request1);
        Assert.Equal(HttpStatusCode.OK, response1.StatusCode);
        var body1 = await response1.Content.ReadFromJsonAsync<JsonElement>();
        var page1 = body1.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("saleId").GetGuid()).ToList();

        using var request2 = new HttpRequestMessage(HttpMethod.Get, "/api/sales?page=2&pageSize=2");
        request2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response2 = await client.SendAsync(request2);
        Assert.Equal(HttpStatusCode.OK, response2.StatusCode);
        var body2 = await response2.Content.ReadFromJsonAsync<JsonElement>();
        var page2 = body2.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("saleId").GetGuid()).ToList();

        Assert.Equal(5, body1.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, page1.Count);
        Assert.Equal(2, page2.Count);
        Assert.DoesNotContain(page2, id => page1.Contains(id));

        using var capRequest = new HttpRequestMessage(HttpMethod.Get, "/api/sales?pageSize=999");
        capRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var capResponse = await client.SendAsync(capRequest);
        Assert.Equal(HttpStatusCode.OK, capResponse.StatusCode);
        var capBody = await capResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(100, capBody.GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public async Task GetSales_NormalizesInvalidPaginationValues()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales?page=0&pageSize=0");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, body.GetProperty("pageNumber").GetInt32());
        Assert.Equal(20, body.GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public async Task GetSales_WithoutAuth_Returns401()
    {
        using var client = CreateClient();
        var response = await client.GetAsync("/api/sales");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetSales_WithoutShop_Returns400()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
