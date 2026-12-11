using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class DiscountPricingIntegrationTests
{
    [Fact]
    public async Task RecordSale_WithItemDiscount_TotalBeforeDiscountMatchesUndiscountedPreview()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var coffeeBarcode = UniqueBarcode();
        var coffeeBatchId = await ReceiveCoffeeAsync(client, ownerToken, coffeeBarcode);

        var lentilsBarcode = UniqueBarcode();
        var (lentilsBatchId, undiscountedTotal) = await VerifyUndiscountedPreviewAsync(
            client,
            ownerToken,
            coffeeBarcode,
            coffeeBatchId,
            lentilsBarcode);

        var discountedTotal = await VerifyDiscountedPreviewAsync(
            client, ownerToken, coffeeBarcode, coffeeBatchId, lentilsBarcode, lentilsBatchId);

        var saleId = await RecordSaleAsync(client, ownerToken, new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Audit Basket",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = discountedTotal,
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode = coffeeBarcode,
                    batchNumber = "B-COFFEE-001",
                    itemName = "Coffee",
                    quantity = 2.5m,
                    costPrice = 150m,
                    salesPrice = 236m,
                    mrp = 250m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = true,
                    inventoryBatchId = coffeeBatchId,
                    itemDiscount = new { type = (int)InstantDiscountType.Percentage, value = 10m },
                },
                new
                {
                    barcode = lentilsBarcode,
                    batchNumber = "B-LENTILS-001",
                    itemName = "Lentils",
                    quantity = 3m,
                    costPrice = 80m,
                    salesPrice = 120m,
                    mrp = 150m,
                    taxRatePercent = 5m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = lentilsBatchId,
                    itemDiscount = new { type = (int)InstantDiscountType.None, value = 0m },
                },
            },
        });

        await VerifyPersistedDiscountAsync(undiscountedTotal, discountedTotal, saleId);
    }

    private static async Task<decimal> VerifyDiscountedPreviewAsync(
        HttpClient client,
        string ownerToken,
        string coffeeBarcode,
        Guid coffeeBatchId,
        string lentilsBarcode,
        Guid lentilsBatchId)
    {
        var discountedPreview = await PreviewSaleAsync(client, ownerToken, new
        {
            saleDiscount = new { type = (int)InstantDiscountType.None, value = 0m },
            items = new[]
            {
                new
                {
                    inventoryBatchId = coffeeBatchId,
                    barcode = coffeeBarcode,
                    batchNumber = "B-COFFEE-001",
                    itemName = "Coffee",
                    quantity = 2.5m,
                    costPrice = 150m,
                    salesPrice = 236m,
                    mrp = 250m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = true,
                    itemDiscount = new { type = (int)InstantDiscountType.Percentage, value = 10m },
                    clientLineKey = (string?)null,
                },
                new
                {
                    inventoryBatchId = lentilsBatchId,
                    barcode = lentilsBarcode,
                    batchNumber = "B-LENTILS-001",
                    itemName = "Lentils",
                    quantity = 3m,
                    costPrice = 80m,
                    salesPrice = 120m,
                    mrp = 150m,
                    taxRatePercent = 5m,
                    isPriceIncludingTax = false,
                    itemDiscount = new { type = (int)InstantDiscountType.None, value = 0m },
                    clientLineKey = (string?)null,
                },
            },
        });
        var discountedTotal = discountedPreview.GetProperty("totalAmount").GetDecimal();
        Assert.Equal(909m, discountedTotal);
        return discountedTotal;
    }

    private static async Task<(Guid lentilsBatchId, decimal undiscountedTotal)> VerifyUndiscountedPreviewAsync(
        HttpClient client,
        string ownerToken,
        string coffeeBarcode,
        Guid coffeeBatchId,
        string lentilsBarcode)
    {
        var lentilsBatchId = await ReceiveLentilsAsync(client, ownerToken, lentilsBarcode);

        var undiscountedPreview = await PreviewSaleAsync(client, ownerToken, new
        {
            saleDiscount = new { type = (int)InstantDiscountType.None, value = 0m },
            items = new[]
            {
                new
                {
                    inventoryBatchId = coffeeBatchId,
                    barcode = coffeeBarcode,
                    batchNumber = "B-COFFEE-001",
                    itemName = "Coffee",
                    quantity = 2.5m,
                    costPrice = 150m,
                    salesPrice = 236m,
                    mrp = 250m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = true,
                    itemDiscount = new { type = (int)InstantDiscountType.None, value = 0m },
                    clientLineKey = (string?)null,
                },
                new
                {
                    inventoryBatchId = lentilsBatchId,
                    barcode = lentilsBarcode,
                    batchNumber = "B-LENTILS-001",
                    itemName = "Lentils",
                    quantity = 3m,
                    costPrice = 80m,
                    salesPrice = 120m,
                    mrp = 150m,
                    taxRatePercent = 5m,
                    isPriceIncludingTax = false,
                    itemDiscount = new { type = (int)InstantDiscountType.None, value = 0m },
                    clientLineKey = (string?)null,
                },
            },
        });
        var undiscountedTotal = undiscountedPreview.GetProperty("totalAmount").GetDecimal();
        Assert.Equal(968m, undiscountedTotal);
        return (lentilsBatchId, undiscountedTotal);
    }

    private async Task VerifyPersistedDiscountAsync(decimal undiscountedTotal, decimal discountedTotal, Guid saleId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).SingleAsync(s => s.Id == saleId);

        Assert.Equal(860m, sale.SubtotalBeforeDiscount);
        Assert.Equal(undiscountedTotal, sale.TotalBeforeDiscount);
        Assert.Equal(50m, sale.TotalDiscountAmount);
        Assert.Equal(99m, sale.TotalTaxAmount);
        Assert.Equal(discountedTotal, sale.TotalAmount);
    }

    private static async Task<Guid> ReceiveCoffeeAsync(HttpClient client, string ownerToken, string coffeeBarcode)
    {
        var coffeeInbound = await AddInventoryAsync(
            client,
            ownerToken,
            coffeeBarcode,
            batchNumber: "B-COFFEE-001",
            quantity: 10m,
            costPrice: 150m,
            salesPrice: 236m,
            taxRatePercent: 18m,
            taxIncluded: true,
            uom: "kg",
            mrp: 250m,
            itemName: "Coffee");
        var coffeeBatchId = coffeeInbound.GetProperty("inventoryBatchId").GetGuid();
        return coffeeBatchId;
    }

    private static async Task<Guid> ReceiveLentilsAsync(HttpClient client, string ownerToken, string lentilsBarcode)
    {
        var lentilsInbound = await AddInventoryAsync(
            client,
            ownerToken,
            lentilsBarcode,
            batchNumber: "B-LENTILS-001",
            quantity: 10m,
            costPrice: 80m,
            salesPrice: 120m,
            taxRatePercent: 5m,
            taxIncluded: false,
            uom: "kg",
            mrp: 150m,
            itemName: "Lentils");
        var lentilsBatchId = lentilsInbound.GetProperty("inventoryBatchId").GetGuid();
        return lentilsBatchId;
    }

    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
    });

    private static string UniqueEmail() => $"discount-pricing-{Guid.NewGuid():N}@test.com";
    private static string UniqueBarcode() => $"DISC-PRICE-{Guid.NewGuid():N}";

    /// <summary>
    /// Enrolls and returns the address as well as the token, so a test that needs a second device
    /// can sign in again. A session is scoped to one shop at a time, so two shops means two
    /// sessions.
    /// </summary>
    private static async Task<(string Email, string Token)> RegisterWithEmailAsync(HttpClient client)
    {
        var email = UniqueEmail();
        var response = await client.EnrollAsync(new
        {
            email,
            password = "Pass123!Aa",
            firstName = "Test",
            lastName = "User",
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}"
        });
        response.EnsureSuccessStatusCode();
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (email, created.GetProperty("accessToken").GetString()!);
    }

    private static async Task<string> SignInAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = "Pass123!Aa" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }

    private static async Task<string> RegisterAsync(HttpClient client)
    {
        var response = await client.EnrollAsync(new
        {
            email = UniqueEmail(),
            password = "Pass123!Aa",
            firstName = "Test",
            lastName = "User",
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}"
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private static async Task<string> CreateShopAsync(HttpClient client, string token)
    {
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
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task<JsonElement> AddInventoryAsync(
        HttpClient client,
        string token,
        string barcode,
        string batchNumber,
        decimal quantity,
        decimal costPrice,
        decimal salesPrice,
        decimal taxRatePercent,
        bool taxIncluded,
        string uom = "pcs",
        decimal? mrp = null,
        string itemName = "Test Item")
#pragma warning restore IB1004
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/inbound");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            itemName,
            barcode,
            itemDescription = (string?)null,
            hsnCode = "1006",
            uom,
            batchNumber,
            quantity,
            totalPurchaseCost = costPrice * quantity,
            mrp = mrp ?? 120m,
            salesPrice,
            taxRatePercent,
            taxIncluded,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            supplierId = (Guid?)null,
            referenceNumber = (string?)null,
            notes = (string?)null,
            performedAt = (DateTimeOffset?)null,
        });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        if (taxRatePercent == 0m)
        {
            var itemId = body.GetProperty("itemId").GetGuid();
            using var patch = new HttpRequestMessage(HttpMethod.Patch, $"/api/items/{itemId}");
            patch.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            patch.Content = JsonContent.Create(new
            {
                name = itemName,
                barcode,
                description = (string?)null,
                uom,
                hsnCode = "1006",
                defaultTaxRatePercent = 0m,
                supplyClass = "Exempt",
            });
            var patchResp = await client.SendAsync(patch);
            patchResp.EnsureSuccessStatusCode();
        }
        return body;
    }

    private static async Task<Guid> CreateDiscountRuleAsync(HttpClient client, string token, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/discounts");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(body);
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        return created.GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> PreviewSaleAsync(HttpClient client, string token, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/sales/preview");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(body);
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> PreviewSaleExpectingBodyAsync(
        HttpClient client,
        string token,
        object body,
        HttpStatusCode expectedStatus)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/sales/preview");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(body);
        var response = await client.SendAsync(request);
        Assert.Equal(expectedStatus, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<Guid> RecordSaleAsync(HttpClient client, string token, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(body);
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saleBody = await response.Content.ReadFromJsonAsync<JsonElement>();
        return saleBody.GetProperty("saleId").GetGuid();
    }
}
