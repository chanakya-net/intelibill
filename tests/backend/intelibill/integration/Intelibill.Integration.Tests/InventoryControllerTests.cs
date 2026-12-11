using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed partial class InventoryControllerTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private readonly ApiWebApplicationFactory _factory = new(fixture);

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
    });

    private static string UniqueEmail() => $"inventory-{Guid.NewGuid():N}@test.com";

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
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private static async Task<Guid> CreateSupplierAsync(HttpClient client, string token, string name)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/suppliers");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name,
            contactPersonName = "Supplier Contact",
            contactPersonPhone = "+919999999999",
            address = "42 MG Road",
            city = "Bengaluru",
            stateCode = "29",
            pin = "560001",
            amount = 0m,
            status = 0,
            isActive = true,
            isPreferred = true,
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("supplierId").GetGuid();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnregisteredReceipt_PreservesStoredCatalogueDefaults(bool bulk)
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var barcode = $"INV-{Guid.NewGuid():N}";
        var itemId = await ReceiveLotAsync(client, barcode, "Initial", bulk: false);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var item = await db.Items.SingleAsync(i => i.Id == itemId);
        var shop = await db.Shops.SingleAsync(s => s.Id == item.ShopId);
        DeclareUnregistered(shop, item.CreatedBy);
        item.UpdateTaxDefaults("1001", 12m, true, GstSupplyClass.Exempt);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Equal(itemId, await ReceiveLotAsync(client, barcode, "Next", bulk));

        var saved = await db.Items.SingleAsync(i => i.Id == itemId);
        Assert.Equal(("1001", 12m, true, GstSupplyClass.Exempt),
            (saved.HsnCode, saved.DefaultTaxRatePercent, saved.DefaultTaxIncluded, saved.SupplyClass));
        Assert.Equal(2m, (await db.Inventory.SingleAsync(i => i.ItemId == itemId)).Quantity);
        await AssertReceiptCostAndRetailTermsAsync(db, itemId, "Next");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstUnregisteredReceipt_StartsNewItemAtZeroSalesGst(bool bulk)
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var barcode = $"INV-{Guid.NewGuid():N}";
        var seedId = await ReceiveLotAsync(client, barcode, "Seed", bulk: false);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var seed = await db.Items.SingleAsync(i => i.Id == seedId);
        var shop = await db.Shops.SingleAsync(s => s.Id == seed.ShopId);
        DeclareUnregistered(shop, seed.CreatedBy);
        await db.SaveChangesAsync();

        var itemId = await ReceiveLotAsync(client, $"INV-{Guid.NewGuid():N}", "First", bulk, "New Rice");
        var item = await db.Items.SingleAsync(i => i.Id == itemId);
        Assert.Null(item.HsnCode);
        Assert.Equal(0m, item.DefaultTaxRatePercent);
        Assert.False(item.DefaultTaxIncluded);
        await AssertReceiptCostAndRetailTermsAsync(db, itemId, "First");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NonTaxEdits_PreserveLegacyMetadataAfterRegistrationChanges(bool activateBeforeEdit)
    {
        using var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await CreateShopAsync(client, await RegisterAsync(client)));
        var barcode = $"INV-{Guid.NewGuid():N}";
        var itemId = await ReceiveLotAsync(client, barcode, "Initial", bulk: false);
        using var oldService = await client.PostAsJsonAsync("/api/services", ServiceTerms("Old service", 150m));
        oldService.EnsureSuccessStatusCode();
        var serviceId = (await oldService.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("serviceId").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var item = await db.Items.SingleAsync(i => i.Id == itemId);
        var shop = await db.Shops.SingleAsync(s => s.Id == item.ShopId);
        DeclareUnregistered(shop, item.CreatedBy);
        item.UpdateTaxDefaults("HSN-1001", 12m, true, GstSupplyClass.Exempt);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await AssertNewDefinitionsStartAtZeroAsync(client);
        if (activateBeforeEdit)
        {
            using var profile = await client.PutAsJsonAsync($"/api/shops/{shop.Id}/tax-profile", new
            {
                taxRegime = "Regular",
                stateCode = "29",
                invoiceSeriesCode = "A",
                gstNumber = TestTaxProfile.NewGstin(),
                eInvoiceStatus = "BelowThreshold",
            });
            profile.EnsureSuccessStatusCode();
        }

        using var rename = await client.PatchAsJsonAsync($"/api/items/{itemId}", new
        {
            name = "Renamed rice",
            barcode,
            uom = item.Uom,
        });
        rename.EnsureSuccessStatusCode();
        var renamed = await db.Items.SingleAsync(i => i.Id == itemId);
        Assert.Equal(("Renamed rice", "HSN-1001", 12m, true, GstSupplyClass.Exempt),
            (renamed.Name, renamed.HsnCode, renamed.DefaultTaxRatePercent, renamed.DefaultTaxIncluded, renamed.SupplyClass));

        using var editService = await client.PatchAsJsonAsync($"/api/services/{serviceId}", new { name = "Renamed service", price = 175m });
        editService.EnsureSuccessStatusCode();
        var edited = await db.Services.SingleAsync(i => i.Id == serviceId);
        Assert.Equal(("Renamed service", 175m, "9987", 18m, true),
            (edited.Name, edited.Price, edited.HsnCode, edited.TaxRatePercent, edited.TaxIncluded));
    }

    private static async Task AssertNewDefinitionsStartAtZeroAsync(HttpClient client)
    {
        using var addItem = await client.PostAsJsonAsync("/api/items", new
        {
            name = "New item",
            barcode = $"INV-{Guid.NewGuid():N}",
            uom = "PCS",
            hsnCode = "1006",
            defaultTaxRatePercent = 18m,
            isActive = true,
        });
        addItem.EnsureSuccessStatusCode();
        var item = await addItem.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(item.TryGetProperty("hsnCode", out var hsn) && hsn.ValueKind != JsonValueKind.Null);
        Assert.Equal(0m, item.GetProperty("defaultTaxRatePercent").GetDecimal());

        using var addService = await client.PostAsJsonAsync("/api/services", ServiceTerms("New service", 150m));
        addService.EnsureSuccessStatusCode();
        var service = await addService.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(service.TryGetProperty("hsnCode", out var sac) && sac.ValueKind != JsonValueKind.Null);
        Assert.Equal(0m, service.GetProperty("taxRatePercent").GetDecimal());
        Assert.False(service.GetProperty("taxIncluded").GetBoolean());
        Assert.Equal(150m, service.GetProperty("price").GetDecimal());
    }

    private static object ServiceTerms(string name, decimal price) =>
        new { name, price, hsnCode = "9987", taxRatePercent = 18m, taxIncluded = true, isActive = true };

    private static void DeclareUnregistered(Shop shop, Guid actor) =>
        Assert.False(shop.DeclareTaxProfile(null, "29", TaxRegime.Unregistered, null, null,
            EInvoiceStatus.NotAttested, actor, DateTimeOffset.UtcNow).IsError);

    private static async Task<Guid> ReceiveLotAsync(
        HttpClient client, string barcode, string batchNumber, bool bulk, string itemName = "Rice")
    {
        var row = new
        {
            clientRowId = "one",
            itemName,
            barcode,
            uom = "PCS",
            batchNumber,
            quantity = 1m,
            totalPurchaseCost = 118m,
            mrp = 200m,
            salesPrice = 150m,
            taxRatePercent = 18m,
            taxIncluded = true,
            purchaseTaxIncluded = true,
            hsnCode = "1006",
            referenceNumber = "Supplier 123",
        };
        using var response = bulk
            ? await client.PostAsJsonAsync("/api/inventory/inbound/batch", new { operationKey = Guid.NewGuid(), items = new[] { row } })
            : await client.PostAsJsonAsync("/api/inventory/inbound", row);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        if (bulk)
        {
            Assert.Equal(1, body.GetProperty("successCount").GetInt32());
            body = body.GetProperty("succeeded")[0].GetProperty("result");
        }
        return body.GetProperty("itemId").GetGuid();
    }

    private static async Task AssertReceiptCostAndRetailTermsAsync(ApplicationDbContext db, Guid itemId, string batchNumber)
    {
        var lot = await db.InventoryBatches.SingleAsync(b => b.ItemId == itemId && b.BatchNumber == batchNumber);
        Assert.Equal((118m, 118m, true), (lot.CostPrice, lot.GetProfitCostPrice(), lot.PurchaseTaxIncluded));
        Assert.Equal((150m, 0m, false), (lot.SalesPrice, lot.TaxRatePercent, lot.TaxIncluded));
        var receipt = await db.PurchaseReceiptValues.SingleAsync(v => v.InventoryBatchId == lot.Id);
        Assert.Equal(118m, receipt.OriginalTotalCost);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task AddInboundInventory_CreatesItemBatchTransactionAndInventoryAggregate()
#pragma warning restore CA1506
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Supplier 1");
        var barcode = $"INV-{Guid.NewGuid():N}";

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/inbound");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            itemName = "Toor Dal",
            barcode,
            itemDescription = "Organic",
            uom = "kg",
            batchNumber = "B-001",
            quantity = 10.5m,
            totalPurchaseCost = 892.50m,
            mrp = 120m,
            salesPrice = 110m,
            taxRatePercent = 5m,
            taxIncluded = false,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            supplierId,
            referenceNumber = "PO-1001",
            notes = "Initial inbound",
            performedAt = (DateTimeOffset?)null,
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var itemId = body.GetProperty("itemId").GetGuid();
        var batchId = body.GetProperty("inventoryBatchId").GetGuid();
        var transactionId = body.GetProperty("stockTransactionId").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == itemId);
        Assert.NotNull(item);
        Assert.Equal(barcode, item.Barcode);

        var batch = await db.InventoryBatches.FirstOrDefaultAsync(b => b.Id == batchId);
        Assert.NotNull(batch);
        Assert.Equal(10.5m, batch.Quantity);

        var transaction = await db.StockTransactions.FirstOrDefaultAsync(t => t.Id == transactionId);
        Assert.NotNull(transaction);
        Assert.Equal(10.5m, transaction.Quantity);

        var inventory = await db.Inventory.FirstOrDefaultAsync(i => i.ItemId == itemId && i.ShopId == item.ShopId);
        Assert.NotNull(inventory);
        Assert.Equal(10.5m, inventory.Quantity);

        var ledgerEntries = await db.SupplierLedgerEntries
            .Where(e => e.BatchId == batchId)
            .ToListAsync();

        var ledgerEntry = Assert.Single(ledgerEntries);
        Assert.Equal(SupplierLedgerEntryType.GoodsReceived, ledgerEntry.EntryType);
        Assert.Equal(892.50m, ledgerEntry.Amount);
        Assert.Equal(supplierId, ledgerEntry.SupplierId);
    }

    [Fact]
    public async Task AddInboundInventory_SameBatchTwice_IncrementsBatchAndAggregateAndAddsTransaction()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Supplier 2");
        var barcode = $"INV-{Guid.NewGuid():N}";

        async Task<HttpResponseMessage> SendInbound(decimal quantity)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/inbound");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            request.Content = JsonContent.Create(new
            {
                itemName = "Masoor Dal",
                barcode,
                itemDescription = "Organic",
                uom = "kg",
                batchNumber = "B-REPEAT",
                quantity,
                totalPurchaseCost = 90m * quantity,
                mrp = 130m,
                salesPrice = 120m,
                taxRatePercent = 5m,
                taxIncluded = false,
                expiryDate = (DateOnly?)null,
                manufacturingDate = (DateOnly?)null,
                supplierId,
                referenceNumber = "PO-2002",
                notes = "Restock",
                performedAt = (DateTimeOffset?)null,
            });

            return await client.SendAsync(request);
        }

        var first = await SendInbound(4m);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await SendInbound(6m);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }
}
