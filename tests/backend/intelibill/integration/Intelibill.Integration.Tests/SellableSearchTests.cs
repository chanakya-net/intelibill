using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class SellableSearchTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private readonly ApiWebApplicationFactory _factory = new(fixture);

    public ValueTask InitializeAsync() => _factory.InitializeAsync();

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<HttpClient> CreateShopClientAsync()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new("https://localhost"),
            AllowAutoRedirect = false,
        });
        using var enrolled = await client.EnrollAsync(new
        {
            email = $"sellable-search-{Guid.NewGuid():N}@example.test",
            password = "Pass123!Aa",
            firstName = "Search",
            lastName = "Owner",
        });
        Assert.True(enrolled.IsSuccessStatusCode, await enrolled.Content.ReadAsStringAsync());

        var auth = await enrolled.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.GetProperty("accessToken").GetString());

        using var created = await client.PostAsJsonAsync("/api/shops", new
        {
            name = $"Search Shop {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
            taxProfile = new
            {
                stateCode = "29",
                taxRegime = "Unregistered",
                eInvoiceStatus = "BelowThreshold",
                invoiceSeriesCode = "A",
            },
        });
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());

        var shop = await created.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            shop.GetProperty("accessToken").GetString());

        return client;
    }

    private static async Task<Guid> ReceiveBatchAsync(
        HttpClient client,
        string itemName,
        string barcode,
        string batchNumber)
    {
        using var response = await client.PostAsJsonAsync("/api/inventory/inbound", new
        {
            itemName,
            barcode,
            uom = "pcs",
            batchNumber,
            quantity = 10m,
            totalPurchaseCost = 600m,
            mrp = 130m,
            salesPrice = 120m,
            taxRatePercent = 5m,
            taxIncluded = false,
            purchaseTaxIncluded = false,
        });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        return payload.GetProperty("inventoryBatchId").GetGuid();
    }

    private static async Task<IReadOnlyList<JsonElement>> SearchSellablesAsync(
        HttpClient client,
        string searchTerm)
    {
        var route = $"/api/sales/sellables?searchTerm={Uri.EscapeDataString(searchTerm)}";
        var payload = await client.GetFromJsonAsync<JsonElement>(route);
        return payload.EnumerateArray().ToArray();
    }

    [Fact]
    public async Task Search_ByExactBarcode_ReturnsTheBatch()
    {
        using var client = await CreateShopClientAsync();
        var barcode = $"890{Guid.NewGuid():N}"[..16];
        var batchId = await ReceiveBatchAsync(client, "Cold Pressed Oil", barcode, "LOT-EXACT");

        var results = await SearchSellablesAsync(client, barcode);

        var match = Assert.Single(results);
        Assert.Equal(batchId, match.GetProperty("inventoryBatchId").GetGuid());
        Assert.Equal(barcode, match.GetProperty("barcode").GetString());
    }

    [Fact]
    public async Task Search_ByBarcodePrefix_ReturnsTheBatch()
    {
        using var client = await CreateShopClientAsync();
        var prefix = $"771{Guid.NewGuid():N}"[..10];
        var barcode = $"{prefix}9942";
        var batchId = await ReceiveBatchAsync(client, "Roasted Almonds", barcode, "LOT-PREFIX");

        var results = await SearchSellablesAsync(client, prefix);

        var match = Assert.Single(results);
        Assert.Equal(batchId, match.GetProperty("inventoryBatchId").GetGuid());
        Assert.Equal(barcode, match.GetProperty("barcode").GetString());
    }

    [Fact]
    public async Task Search_ByBarcodeContainingPercent_MatchesLiterally()
    {
        using var client = await CreateShopClientAsync();
        var percentBatchId = await ReceiveBatchAsync(client, "Literal Percent Pack", "A%1", "LOT-PCT-1");
        await ReceiveBatchAsync(client, "Plain Alpha Pack", "AB1", "LOT-PCT-2");

        var results = await SearchSellablesAsync(client, "A%");

        var match = Assert.Single(results);
        Assert.Equal(percentBatchId, match.GetProperty("inventoryBatchId").GetGuid());
        Assert.Equal("A%1", match.GetProperty("barcode").GetString());
    }

    [Fact]
    public async Task Search_ByName_StillReturnsTheBatch()
    {
        using var client = await CreateShopClientAsync();
        var uniqueWord = $"Cardamom{Guid.NewGuid():N}"[..16];
        var batchId = await ReceiveBatchAsync(client, $"Green {uniqueWord} Pods", "BAR-NAME-01", "LOT-NAME");

        var results = await SearchSellablesAsync(client, uniqueWord);

        var match = Assert.Single(results);
        Assert.Equal(batchId, match.GetProperty("inventoryBatchId").GetGuid());
        Assert.Equal("BAR-NAME-01", match.GetProperty("barcode").GetString());
    }
}
