using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Api.Controllers;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public abstract class PurchaseOrdersControllerTestBase(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private protected readonly ApiWebApplicationFactory _factory = new(fixture);

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private protected HttpClient CreateClient() => _factory.CreateClient(
        new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

    private protected static string UniqueEmail() => $"po-{Guid.NewGuid():N}@test.com";

    private protected static string UniquePhone() => $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}";

    private protected static async Task<string> RegisterAsync(HttpClient client)
    {
        var response = await client.EnrollAsync(new
        {
            email = UniqueEmail(),
            password = "Pass123!Aa",
            firstName = "Test",
            lastName = "User",
            phoneNumber = UniquePhone(),
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private protected static async Task<string> CreateShopAsync(HttpClient client, string token)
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
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private protected static async Task<string> LoginAsync(HttpClient client, string email, string password)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new
        {
            identifier = email,
            password,
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private protected static async Task<Guid> GetShopIdFromTokenAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/shops/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.EnumerateArray().First().GetProperty("shopId").GetGuid();
    }

    private protected static async Task<(string Email, string Password)> AddUserAsync(
        HttpClient client,
        string ownerToken,
        Guid shopId,
        string role)
    {
        var userEmail = UniqueEmail();
        var userPassword = "Pass123!Aa";

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            shopIds = new[] { shopId },
            email = userEmail,
            firstName = "Shop",
            lastName = role,
            phoneNumber = UniquePhone(),
            password = userPassword,
            confirmPassword = userPassword,
            role,
        });
        using var response = await client.SeedVerifiedStaffAsync(request);
        response.EnsureSuccessStatusCode();

        return (userEmail, userPassword);
    }

    private protected static async Task<(string Email, string Password)> AddStaffAsync(HttpClient client, string ownerToken, Guid shopId) =>
        await AddUserAsync(client, ownerToken, shopId, "Staff");

    private protected static async Task<(string Email, string Password)> AddManagerAsync(
        HttpClient client,
        string ownerToken,
        Guid shopId) =>
        await AddUserAsync(client, ownerToken, shopId, "Manager");

    private protected static async Task<Guid> CreateItemAsync(HttpClient client, string token, string name)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/items");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name,
            barcode = $"ITM-{Guid.NewGuid():N}",
            uom = "pcs",
            isActive = true,
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetGuid();
    }

    private protected static async Task<JsonElement> CreateDraftAsync(
        HttpClient client,
        string token,
        string prefix,
        string? supplierName = null,
        string? supplierReference = null)
    {
        var itemAId = await CreateItemAsync(client, token, $"Item A {prefix}");
        var itemBId = await CreateItemAsync(client, token, $"Item B {prefix}");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/purchase-orders");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            notes = $"Draft for {prefix}",
            supplierName,
            supplierReference,
            lines = new[]
            {
                new { itemId = itemAId, description = "Item A", expectedQuantity = 3, unitCost = 100m },
                new { itemId = itemBId, description = "Item B", expectedQuantity = 2, unitCost = 25m },
            },
        });

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private protected static async Task<Guid> CreateSupplierAsync(HttpClient client, string token, string name)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/suppliers");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name,
            address = "42 MG Road",
            city = "Bengaluru",
            stateCode = "29",
            pin = "560001",
            isActive = true,
            isPreferred = false,
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("supplierId").GetGuid();
    }

    private protected static async Task<JsonElement> CreateDraftWithSupplierAsync(
        HttpClient client,
        string token,
        Guid supplierId,
        string prefix)
    {
        var itemId = await CreateItemAsync(client, token, $"Item {prefix}");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/purchase-orders");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            supplierId,
            notes = $"Draft for {prefix}",
            lines = new[]
            {
                new { itemId, description = "Item A", expectedQuantity = 3, unitCost = 100m },
            },
        });

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private protected static async Task<(Guid PurchaseOrderId, Guid LineId)> CreatePlacedSingleLinePoAsync(
        HttpClient client,
        string token,
        Guid supplierId,
        string prefix,
        int expectedQuantity = 1)
    {
        var itemId = await CreateItemAsync(client, token, $"Receive Item {prefix}");

        using var createRequest = new HttpRequestMessage(HttpMethod.Post, "/api/purchase-orders");
        createRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        createRequest.Content = JsonContent.Create(new
        {
            supplierId,
            notes = $"Receive draft {prefix}",
            lines = new[]
            {
                new { itemId, description = "Receive Item", expectedQuantity, unitCost = 10m },
            },
        });

        var createResponse = await client.SendAsync(createRequest);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var draft = await createResponse.Content.ReadFromJsonAsync<JsonElement>();
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();
        var lineId = draft.GetProperty("lines")[0].GetProperty("lineId").GetGuid();

        using var placeRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{poId}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await client.SendAsync(placeRequest)).EnsureSuccessStatusCode();

        return (poId, lineId);
    }

    private protected static async Task<(Guid PurchaseOrderId, Guid FirstLineId, Guid SecondLineId)> CreatePlacedTwoLinePoAsync(
        HttpClient client,
        string token,
        Guid supplierId,
        string prefix,
        int expectedQuantity = 1)
    {
        var firstItemId = await CreateItemAsync(client, token, $"Receive Item A {prefix}");
        var secondItemId = await CreateItemAsync(client, token, $"Receive Item B {prefix}");

        using var createRequest = new HttpRequestMessage(HttpMethod.Post, "/api/purchase-orders");
        createRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        createRequest.Content = JsonContent.Create(new
        {
            supplierId,
            notes = $"Receive draft {prefix}",
            lines = new[]
            {
                new { itemId = firstItemId, description = "Receive Item A", expectedQuantity, unitCost = 10m },
                new { itemId = secondItemId, description = "Receive Item B", expectedQuantity, unitCost = 20m },
            },
        });

        var createResponse = await client.SendAsync(createRequest);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var draft = await createResponse.Content.ReadFromJsonAsync<JsonElement>();
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();
        var firstLineId = draft.GetProperty("lines")[0].GetProperty("lineId").GetGuid();
        var secondLineId = draft.GetProperty("lines")[1].GetProperty("lineId").GetGuid();

        using var placeRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{poId}/place");
        placeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await client.SendAsync(placeRequest)).EnsureSuccessStatusCode();

        return (poId, firstLineId, secondLineId);
    }

    private protected static HttpRequestMessage CreateReceiveRequest(
        string token,
        Guid purchaseOrderId,
        Guid lineId,
        string batchNumber,
        int quantity = 1)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{purchaseOrderId}/receipts");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            referenceNumber = $"REF-{batchNumber}",
            notes = "Received via test",
            lines = new[]
            {
                new
                {
                    purchaseOrderLineId = lineId,
                    barcode = $"IT-{lineId:N}",
                    batchNumber,
                    quantity,
                    totalPurchaseCost = 10m,
                    mrp = 12m,
                    salesPrice = 11m,
                    taxRatePercent = 5m,
                    taxIncluded = false,
                    purchaseTaxIncluded = false,
                    expiryDate = (DateOnly?)null,
                    manufacturingDate = (DateOnly?)null,
                },
            },
        });

        return request;
    }

    private protected static ReceivePurchaseOrderLineRequest Lot(Guid lineId, string batch, int quantity, decimal cost) =>
        new(lineId, "REPEATED-PRODUCT", batch, quantity, cost, 30, 20, 5, false, true, null, null, Guid.NewGuid());

    private protected static async Task<HttpResponseMessage> PostLotsAsync(HttpClient client, string token, Guid poId,
        IReadOnlyList<ReceivePurchaseOrderLineRequest> lines, Guid? operationId = null, DateTimeOffset? receivedAt = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{poId}/receipts");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new ReceivePurchaseOrderRequest("REF-LOTS", "Lots", receivedAt, lines, operationId));
        var response = await client.SendAsync(request);
        return response;
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private protected async Task AssertPostingAsync(
        Guid poId,
        Guid supplierId,
        int receiptCount,
        int lotCount,
        decimal quantity,
        decimal value,
        int operations)
#pragma warning restore IB1004
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(receiptCount, await db.PurchaseOrderReceipts.CountAsync(r => r.PurchaseOrderId == poId));
        Assert.Equal(lotCount, await db.PurchaseOrderReceiptLines.CountAsync());
        Assert.Equal(lotCount, await db.InventoryBatches.CountAsync());
        Assert.Equal(lotCount, await db.StockTransactions.CountAsync());
        Assert.Equal(quantity, await db.StockTransactions.SumAsync(t => t.Quantity));
        Assert.Equal(quantity, await db.Inventory.SumAsync(i => i.Quantity));
        Assert.Equal(lotCount, await db.PurchaseReceiptValues.CountAsync());
        Assert.Equal(value, await db.PurchaseReceiptValues.SumAsync(v => v.OriginalTotalCost));
        Assert.Equal(value, await db.SupplierLedgerEntries.Where(e => e.SupplierId == supplierId).SumAsync(e => e.Amount));
        Assert.Equal(
            operations,
            await db.OperationReceipts.CountAsync(r => r.OperationType == FinancialOperationType.PurchaseOrderReceipt));
        Assert.Equal(quantity, await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == poId).SumAsync(l => l.ReceivedQuantity));
    }
}
