using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public abstract class ItemsControllerTestBase(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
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

    private protected HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
    });

    private protected static HttpClient CreateClient(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        IdentityTestMailbox.Factories.Add(client, factory);
        return client;
    }

    private protected static string UniqueEmail() => $"items-{Guid.NewGuid():N}@test.com";

    /// <summary>
    /// Enrolls and returns the address as well as the token, so a test that needs a second device
    /// can sign in again. A device is scoped to one shop at a time, so two shops means two
    /// sessions.
    /// </summary>
    private protected static async Task<(string Email, string Token)> RegisterWithEmailAsync(HttpClient client)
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

    private protected static async Task<string> SignInAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = "Pass123!Aa" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }

    private protected static async Task<string> RegisterAsync(HttpClient client)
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
        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"AddItem failed ({(int)response.StatusCode}): {errorBody}");
        }
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private protected static async Task<(Guid ShopId, string Token)> CreateShopAsyncWithId(HttpClient client, string token)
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
        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"AddItem failed ({(int)response.StatusCode}): {errorBody}");
        }

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("activeShopId").GetGuid(), body.GetProperty("accessToken").GetString()!);
    }

    private protected static async Task<(Guid UserId, string Email, string Password)> AddUserAsync(
        HttpClient client,
        string ownerToken,
        Guid shopId,
        string role)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            shopIds = new[] { shopId },
            email = UniqueEmail(),
            firstName = "Shop",
            lastName = role,
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
            password = "Pass123!Aa",
            confirmPassword = "Pass123!Aa",
            role,
        });

        using var response = await client.SeedVerifiedStaffAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"AddUser failed ({(int)response.StatusCode}): {errorBody}");
        }

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (
            body.GetProperty("userId").GetGuid(),
            body.GetProperty("email").GetString()!,
            "Pass123!Aa");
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

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private protected static async Task<Guid> AddItemAsync(
        HttpClient client,
        string token,
        string name,
        string barcode,
        bool isActive,
        string? description = null,
        string uom = "kg",
        string? hsnCode = null)
#pragma warning restore IB1004
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/items");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name,
            barcode,
            description,
            uom,
            isActive,
            hsnCode,
            defaultTaxRatePercent = 0m,
        });

        var response = await client.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"AddItem failed ({(int)response.StatusCode}): {errorBody}");
        }

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetGuid();
    }

    private protected static async Task<string> GenerateItemBarcodeAsync(HttpClient client, string ownerToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/items/barcodes/generate");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("barcode").GetString()!;
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private protected static async Task SeedInventoryAsync(
        ApplicationDbContext db,
        Guid shopId,
        Guid itemId,
        Guid createdBy,
        decimal quantity,
        decimal reorderLevel,
        params CatalogBatchSeed[] batches)
#pragma warning restore IB1004
    {
        var inventory = Inventory.Create(shopId, itemId, quantity, reorderLevel, Math.Max(quantity, reorderLevel), createdBy).Value;
        await db.Inventory.AddAsync(inventory);

        foreach (var batchSeed in batches)
        {
            var batch = InventoryBatch.Create(
                shopId,
                itemId,
                batchSeed.BatchNumber,
                batchSeed.Quantity,
                batchSeed.CostPrice,
                batchSeed.Mrp,
                batchSeed.SalesPrice,
                0m,
                false,
                null,
                null,
                null,
                createdBy).Value;

            SetTimestamps(batch, batchSeed.CreatedAt, batchSeed.UpdatedAt);
            await db.InventoryBatches.AddAsync(batch);
        }

        await db.SaveChangesAsync();
    }

    private protected static void SetTimestamps(BaseEntity entity, DateTimeOffset createdAt, DateTimeOffset? updatedAt = null)
    {
        typeof(BaseEntity).GetProperty(nameof(BaseEntity.CreatedAt))!.SetValue(entity, createdAt);
        typeof(BaseEntity).GetProperty(nameof(BaseEntity.UpdatedAt))!.SetValue(entity, updatedAt);
    }

    private protected async Task<CatalogSeedData> SeedCatalogAsync(HttpClient client)
    {
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        // Search spans all of these fields. Keep each search term unique within this shop's catalog.
        const string inStockName = "Alpha In Stock";
        const string inStockBarcode = "CAT-1";
        const string reorderName = "Bravo Reorder";
        const string reorderBarcode = "CAT-2";
        const string outOfStockName = "Charlie Out";
        const string outOfStockBarcode = "CAT-3";
        const string inactiveName = "Delta Inactive";
        const string inactiveBarcode = "CAT-4";

        const string inStockDescription = "premium alpha desc";
        const string reorderUom = "bx";
        const string outOfStockHsnCode = "1234";

        var inStockItemId = await AddItemAsync(
            client,
            ownerToken,
            inStockName,
            inStockBarcode,
            isActive: true,
            description: inStockDescription,
            uom: "kg");
        var reorderItemId = await AddItemAsync(client, ownerToken, reorderName, reorderBarcode, isActive: true, uom: reorderUom);
        await AddItemAsync(client, ownerToken, outOfStockName, outOfStockBarcode, isActive: true, hsnCode: outOfStockHsnCode);
        await AddItemAsync(client, ownerToken, inactiveName, inactiveBarcode, isActive: false);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var inStockItem = await db.Items.SingleAsync(item => item.Id == inStockItemId);
            var reorderItem = await db.Items.SingleAsync(item => item.Id == reorderItemId);

            await SeedInventoryAsync(
                db,
                inStockItem.ShopId,
                inStockItem.Id,
                inStockItem.CreatedBy,
                quantity: 10m,
                reorderLevel: 5m,
                new CatalogBatchSeed("B-OLD", 4m, 1m, 15m, 11m, new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero)),
                new CatalogBatchSeed("B-NEW", 6m, 2m, 18m, 13m, new DateTimeOffset(2026, 5, 2, 0, 0, 0, TimeSpan.Zero)));

            await SeedInventoryAsync(
                db,
                reorderItem.ShopId,
                reorderItem.Id,
                reorderItem.CreatedBy,
                quantity: 2m,
                reorderLevel: 5m,
                new CatalogBatchSeed("B-REORDER", 2m, 1m, 25m, 20m, new DateTimeOffset(2026, 5, 3, 0, 0, 0, TimeSpan.Zero)));
        }

        return new CatalogSeedData(
            ownerToken,
            inStockName,
            inStockBarcode,
            inStockDescription,
            reorderName,
            reorderBarcode,
            reorderUom,
            outOfStockName,
            outOfStockBarcode,
            outOfStockHsnCode,
            inactiveName,
            inactiveBarcode);
    }

    private protected static decimal? ReadDecimalOrNull(JsonElement element) =>
        element.ValueKind == JsonValueKind.Null ? null : element.GetDecimal();

    private protected sealed record CatalogSeedData(
        string OwnerToken,
        string InStockName,
        string InStockBarcode,
        string InStockDescription,
        string ReorderName,
        string ReorderBarcode,
        string ReorderUom,
        string OutOfStockName,
        string OutOfStockBarcode,
        string OutOfStockHsnCode,
        string InactiveName,
        string InactiveBarcode);

    private protected sealed record CatalogBatchSeed(
        string BatchNumber,
        decimal Quantity,
        decimal CostPrice,
        decimal Mrp,
        decimal SalesPrice,
        DateTimeOffset CreatedAt,
        DateTimeOffset? UpdatedAt = null);

    private protected sealed class FakeExternalProductLookupService(ErrorOr<ExternalProductLookupResult?> result)
        : IExternalProductLookupService
    {
        public int CallCount { get; private set; }

        public string? LastAuthorizationHeader { get; private set; }

        public Task<ErrorOr<ExternalProductLookupResult?>> LookupByBarcodeAsync(
            string barcode,
            string? authorizationHeader,
            CancellationToken cancellationToken)
        {
            CallCount++;
            LastAuthorizationHeader = authorizationHeader;
            return Task.FromResult(result);
        }
    }

    private protected static string CreateQrLikeBarcode() =>
        $"QR|01|{Guid.NewGuid():N}|TRACE|{Guid.NewGuid():N}|PAYLOAD|{new string('E', 24)}";
}
