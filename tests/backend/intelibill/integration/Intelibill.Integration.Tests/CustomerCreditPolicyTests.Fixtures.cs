using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class CustomerCreditPolicyTests
{
    private static void AssertStatementReconciles(JsonElement account)
    {
        var signed = account.GetProperty("ledgerEntries").EnumerateArray().Sum(e => e.GetProperty("signedAmount").GetDecimal());
        Assert.Equal(
            account.GetProperty("closingBalance").GetDecimal(),
            account.GetProperty("openingBalance").GetDecimal() + signed);
    }

    private sealed record StockBatch(Guid BatchId, string Barcode, string BatchNumber);

    private sealed class Shop(HttpClient client, string token) : IDisposable
    {
        public HttpClient Client { get; } = client;
        public string Token { get; } = token;

        public Task<Shop> CloneAsync(ApiWebApplicationFactory factory) =>
            Task.FromResult(new Shop(factory.CreateClient(ClientOptions), Token));

        public void Dispose() => Client.Dispose();
    }

    private async Task<Shop> OpenShopAsync()
    {
        var client = _factory.CreateClient(ClientOptions);
        var enrolled = await client.EnrollAsync(new
        {
            email = $"credit-{Guid.NewGuid():N}@test.com",
            password = "Pass123!Aa",
            firstName = "Credit",
            lastName = "Owner",
        });
        enrolled.EnsureSuccessStatusCode();
        var token = (await enrolled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name = $"Shop {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
            gstNumber = TestTaxProfile.NewGstin(),
            taxProfile = TestTaxProfile.Regular,
        });
        using var created = await client.SendAsync(request);
        created.EnsureSuccessStatusCode();
        var shopToken = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
        return new Shop(client, shopToken);
    }

    private static async Task<HttpResponseMessage> SendAsync(Shop shop, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", shop.Token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await shop.Client.SendAsync(request);
    }

    private static async Task<Guid> AddCustomerAsync(
        Shop shop,
        decimal creditLimit,
        string policy,
        int? termsDays = null,
        bool isActive = true)
    {
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/customers", new
        {
            name = "Credit Customer",
            phoneNumber = $"+9198{Random.Shared.Next(10_000_000, 99_999_999)}",
            address = (string?)null,
            isActive,
            creditLimit,
            creditPolicyMode = policy,
            creditTermsDays = termsDays,
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, content);
        return JsonSerializer.Deserialize<JsonElement>(content).GetProperty("customerId").GetGuid();
    }

    private static async Task<StockBatch> ReceiveStockAsync(Shop shop, decimal quantity, decimal salesPrice)
    {
        var barcode = $"CRD-{Guid.NewGuid():N}"[..20];
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/inventory/inbound", new
        {
            itemName = "Credit Item",
            barcode,
            itemDescription = (string?)null,
            hsnCode = "1006",
            uom = "pcs",
            batchNumber = "B-001",
            quantity,
            totalPurchaseCost = quantity * salesPrice / 2m,
            mrp = salesPrice,
            salesPrice,
            taxRatePercent = 0m,
            taxIncluded = false,
            purchaseTaxIncluded = false,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            supplierId = (Guid?)null,
            referenceNumber = (string?)null,
            notes = (string?)null,
            performedAt = (DateTimeOffset?)null,
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, content);
        var payload = JsonSerializer.Deserialize<JsonElement>(content);
        var itemId = payload.GetProperty("itemId").GetGuid();
        var batchId = payload.GetProperty("inventoryBatchId").GetGuid();
        using var patch = await SendAsync(shop, HttpMethod.Patch, $"/api/items/{itemId}", new
        {
            name = "Credit Item",
            barcode,
            description = (string?)null,
            uom = "pcs",
            hsnCode = "1006",
            defaultTaxRatePercent = 0m,
            supplyClass = "Exempt",
        });
        patch.EnsureSuccessStatusCode();
        return new StockBatch(batchId, barcode, "B-001");
    }

    private static Task<HttpResponseMessage> SellGoodsAsync(Shop shop, Guid customerId, StockBatch batch, decimal quantity) =>
        SendAsync(shop, HttpMethod.Post, "/api/sales", new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId,
            customerName = "Credit Customer",
            customerPhone = (string?)null,
            paymentMethod = (int)PaymentMethod.Credit,
            paidAmount = 0m,
            dueAmount = quantity * 10m,
            items = new[]
            {
                new
                {
                    barcode = batch.Barcode,
                    batchNumber = batch.BatchNumber,
                    itemName = "Credit Item",
                    quantity,
                    costPrice = 5m,
                    salesPrice = 10m,
                    mrp = 10m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batch.BatchId,
                },
            },
        });

    private static async Task<Guid> AddServiceAsync(Shop shop, decimal price)
    {
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/services", new
        {
            name = $"Service {Guid.NewGuid():N}"[..20],
            description = "Credit test service",
            price,
            hsnCode = "9987",
            supplyClass = "Exempt",
            taxRatePercent = 0m,
            taxIncluded = false,
            isActive = true,
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("serviceId").GetGuid();
    }

    private static async Task<Guid> SellServiceAsync(Shop shop, Guid customerId, decimal price, decimal due, object? creditOverride = null)
    {
        using var response = await SellServiceAsync(shop, customerId, price, due, expectCreated: true, creditOverride);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, content);
        return JsonSerializer.Deserialize<JsonElement>(content).GetProperty("saleId").GetGuid();
    }

    private static async Task<HttpResponseMessage> SellServiceAsync(
        Shop shop,
        Guid customerId,
        decimal price,
        decimal due,
        bool expectCreated,
        object? creditOverride = null)
    {
        _ = expectCreated;
        var serviceId = await AddServiceAsync(shop, price);
        return await SendAsync(shop, HttpMethod.Post, "/api/sales", new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId,
            customerName = "Credit Customer",
            customerPhone = (string?)null,
            paymentMethod = (int)(due > 0m ? PaymentMethod.Credit : PaymentMethod.Cash),
            paidAmount = price - due,
            dueAmount = due,
            items = new[]
            {
                new
                {
                    barcode = "SVC-CRD",
                    batchNumber = string.Empty,
                    itemName = "Credit Service",
                    quantity = 1m,
                    costPrice = 0m,
                    salesPrice = price,
                    mrp = 0m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = Guid.Empty,
                    lineType = "Service",
                    serviceId,
                },
            },
            creditOverride,
        });
    }

    private async Task<HttpResponseMessage> ReturnServiceAsync(Shop shop, Guid saleId, decimal amount)
    {
        var lineId = await QueryAsync(db => db.SaleItems.Where(i => i.SaleId == saleId).Select(i => i.Id).SingleAsync());
        return await SendAsync(shop, HttpMethod.Post, $"/api/sales/{saleId}/returns", new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Credit return",
            items = new[]
            {
                new
                {
                    saleItemId = lineId,
                    quantity = 1m,
                    lineType = (int)SaleLineType.Service,
                    condition = (int?)null,
                    approvedRefundAmount = amount,
                    notes = (string?)null,
                },
            },
        });
    }

    private static async Task<JsonElement> GetAccountAsync(Shop shop, Guid customerId)
    {
        using var response = await SendAsync(shop, HttpMethod.Get, $"/api/customers/{customerId}/account");
        return await ReadAsync(response);
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {content}");
        return JsonSerializer.Deserialize<JsonElement>(content);
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {content}");
        Assert.Contains(code, content, StringComparison.Ordinal);
    }

    private async Task<T> QueryAsync<T>(Func<ApplicationDbContext, Task<T>> query)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }
}
