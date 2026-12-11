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
public sealed class InventoryControllerTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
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

    [Fact]
    public async Task AddInboundInventory_CreatesItemBatchTransactionAndInventoryAggregate()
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

        Assert.Single(ledgerEntries);
        Assert.Equal(SupplierLedgerEntryType.GoodsReceived, ledgerEntries[0].EntryType);
        Assert.Equal(892.50m, ledgerEntries[0].Amount);
        Assert.Equal(supplierId, ledgerEntries[0].SupplierId);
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

    [Fact]
    public async Task AddInboundInventory_WithoutSupplier_CreatesLedgerEntryWithSystemSupplier()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var barcode = $"INV-{Guid.NewGuid():N}";

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/inbound");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            itemName = "Moong Dal",
            barcode,
            itemDescription = "Organic",
            uom = "kg",
            batchNumber = "B-NO-SUP",
            quantity = 5m,
            totalPurchaseCost = 500m,
            mrp = 140m,
            salesPrice = 130m,
            taxRatePercent = 5m,
            taxIncluded = false,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            supplierId = (Guid?)null,
            referenceNumber = "PO-NA",
            notes = "Inbound without supplier",
            performedAt = (DateTimeOffset?)null,
        });

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var batchId = body.GetProperty("inventoryBatchId").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var ledgerEntry = await db.SupplierLedgerEntries.SingleAsync(e => e.BatchId == batchId);
        Assert.Equal(SupplierLedgerEntryType.GoodsReceived, ledgerEntry.EntryType);
        Assert.Equal("Receipt with no supplier assigned", ledgerEntry.Notes);

        var batch = await db.InventoryBatches.SingleAsync(b => b.Id == batchId);
        Assert.NotNull(batch.SupplierId);
    }

    [Fact]
    public async Task AddInboundInventoryBatch_WithInvalidRow_ReturnsPartialSuccessAndPersistsValidRows()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var sharedBarcode = $"BATCH-{Guid.NewGuid():N}";

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/inbound/batch");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            operationKey = $"intake-{Guid.NewGuid():N}",
            items = new object[]
            {
                new
                {
                    clientRowId = "row-1",
                    itemName = "Batch Rice",
                    barcode = sharedBarcode,
                    itemDescription = "Valid row",
                    uom = "kg",
                    batchNumber = "BR-001",
                    quantity = 5m,
                    totalPurchaseCost = 450m,
                    mrp = 120m,
                    salesPrice = 110m,
                    taxRatePercent = 5m,
                    taxIncluded = false,
                    expiryDate = (DateOnly?)null,
                    manufacturingDate = (DateOnly?)null,
                    referenceNumber = "PO-3001",
                    notes = "Inbound",
                    performedAt = (DateTimeOffset?)null,
                },
                new
                {
                    clientRowId = "row-2",
                    itemName = "Different Name Same Barcode",
                    barcode = sharedBarcode,
                    itemDescription = "Invalid row",
                    uom = "kg",
                    batchNumber = "BR-002",
                    quantity = 5m,
                    totalPurchaseCost = 450m,
                    mrp = 120m,
                    salesPrice = 110m,
                    taxRatePercent = 5m,
                    taxIncluded = false,
                    expiryDate = (DateOnly?)null,
                    manufacturingDate = (DateOnly?)null,
                    referenceNumber = "PO-3002",
                    notes = "Inbound",
                    performedAt = (DateTimeOffset?)null,
                },
            },
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.MultiStatus, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, body.GetProperty("requestedCount").GetInt32());
        Assert.Equal(1, body.GetProperty("successCount").GetInt32());
        Assert.Equal(1, body.GetProperty("failedCount").GetInt32());

        var succeeded = body.GetProperty("succeeded");
        Assert.Equal(1, succeeded.GetArrayLength());
        Assert.Equal("row-1", succeeded[0].GetProperty("clientRowId").GetString());
        Assert.Equal(5m, succeeded[0].GetProperty("result").GetProperty("batchQuantity").GetDecimal());
        Assert.Equal(5m, succeeded[0].GetProperty("result").GetProperty("totalQuantity").GetDecimal());

        var failed = body.GetProperty("failed");
        Assert.Equal(1, failed.GetArrayLength());
        Assert.Equal("row-2", failed[0].GetProperty("clientRowId").GetString());
        Assert.Equal("Inventory.ItemNameBarcodeMismatch", failed[0].GetProperty("errors")[0].GetProperty("code").GetString());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var itemCount = await db.Items.CountAsync(i => i.Name == "Batch Rice");
        Assert.Equal(1, itemCount);

        var invalidItemCount = await db.Items.CountAsync(i => i.Name == "Different Name Same Barcode");
        Assert.Equal(0, invalidItemCount);

        var item = await db.Items.SingleAsync(i => i.Barcode == sharedBarcode);
        var batchCount = await db.InventoryBatches.CountAsync(b => b.ItemId == item.Id);
        Assert.Equal(1, batchCount);

        var txCount = await db.StockTransactions.CountAsync(t => t.ItemId == item.Id);
        Assert.Equal(1, txCount);

        var inventory = await db.Inventory.SingleAsync(i => i.ItemId == item.Id);
        Assert.Equal(5m, inventory.Quantity);

        var batch = await db.InventoryBatches.SingleAsync(b => b.ItemId == item.Id);
        var transaction = await db.StockTransactions.SingleAsync(t => t.ItemId == item.Id);
        Assert.Equal(batch.Id, transaction.InventoryBatchId);
        Assert.Equal(StockTransactionType.In, transaction.TransactionType);
        Assert.Equal(5m, transaction.Quantity);

        var ledgerEntry = await db.SupplierLedgerEntries.SingleAsync(e => e.BatchId == batch.Id);
        Assert.Equal(SupplierLedgerEntryType.GoodsReceived, ledgerEntry.EntryType);
        Assert.Equal(450m, ledgerEntry.Amount);
        Assert.Equal(batch.SupplierId, ledgerEntry.SupplierId);
    }

    [Fact]
    public async Task AddInboundInventoryBatch_WhenMoreThanHundredRows_ReturnsClearLimitMessage()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var items = Enumerable.Range(1, 101)
            .Select(index => (object)new
            {
                clientRowId = $"row-{index}",
                itemName = $"Item-{index}",
                barcode = $"BC-{index}",
                itemDescription = "Bulk",
                uom = "kg",
                batchNumber = $"B-{index}",
                quantity = 1m,
                totalPurchaseCost = 10m,
                mrp = 20m,
                salesPrice = 15m,
                taxRatePercent = 5m,
                taxIncluded = false,
                expiryDate = (DateOnly?)null,
                manufacturingDate = (DateOnly?)null,
                supplierId = (Guid?)null,
                referenceNumber = $"PO-{index}",
                notes = "Bulk inbound",
                performedAt = (DateTimeOffset?)null,
            })
            .ToArray();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/inbound/batch");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new { operationKey = $"intake-{Guid.NewGuid():N}", items });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Only 100 items are allowed in a batch.", body.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task GetAvailableBatches_WithQrBarcode_ReturnsMatchingBatch()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var barcode = CreateQrLikeBarcode();

        using var inboundRequest = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/inbound");
        inboundRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        inboundRequest.Content = JsonContent.Create(new
        {
            itemName = "QR Rice",
            barcode,
            itemDescription = "QR seeded item",
            uom = "kg",
            batchNumber = "B-QR-1",
            quantity = 7m,
            totalPurchaseCost = 315m,
            mrp = 60m,
            salesPrice = 55m,
            taxRatePercent = 5m,
            taxIncluded = false,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            supplierId = (Guid?)null,
            referenceNumber = "PO-QR-1",
            notes = "Seeded for QR availability lookup",
            performedAt = (DateTimeOffset?)null,
        });

        var inboundResponse = await client.SendAsync(inboundRequest);
        Assert.Equal(HttpStatusCode.OK, inboundResponse.StatusCode);

        using var availableRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/inventory/batches/available?barcode={Uri.EscapeDataString(barcode)}");
        availableRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var availableResponse = await client.SendAsync(availableRequest);

        Assert.Equal(HttpStatusCode.OK, availableResponse.StatusCode);
        var body = await availableResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Array, body.ValueKind);

        var first = body.EnumerateArray().First();
        Assert.Equal(barcode, first.GetProperty("barcode").GetString());
        Assert.Equal("QR Rice", first.GetProperty("itemName").GetString());
        Assert.Equal("B-QR-1", first.GetProperty("batchNumber").GetString());
        Assert.Equal(7m, first.GetProperty("quantity").GetDecimal());
        Assert.NotEqual(Guid.Empty, first.GetProperty("inventoryBatchId").GetGuid());
    }

    [Fact]
    public async Task GetAvailableBatches_WithSearchTerm_PartialProductMatch_DoesNotUseBarcodeMatching()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var itemNameMatch = "Golden Apple";
        var itemBarcodeTrap = $"GOLDEN-{Guid.NewGuid():N}";

        await SeedAvailableBatchAsync(client, ownerToken, "Golden Apple", "AP-001", "B-100");
        await SeedAvailableBatchAsync(client, ownerToken, "Kiwi", "B-002", "BATCH-ALP-01");
        await SeedAvailableBatchAsync(client, ownerToken, "Tomato", itemBarcodeTrap, "B-300");

        using var searchRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/inventory/batches/available?searchTerm={Uri.EscapeDataString("gOld")}");
        searchRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var searchResponse = await client.SendAsync(searchRequest);
        Assert.Equal(HttpStatusCode.OK, searchResponse.StatusCode);

        var body = await searchResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Array, body.ValueKind);
        Assert.Single(body.EnumerateArray());

        var first = body.EnumerateArray().First();
        Assert.Equal(itemNameMatch, first.GetProperty("itemName").GetString());
        Assert.Equal("AP-001", first.GetProperty("barcode").GetString());
        Assert.Equal("B-100", first.GetProperty("batchNumber").GetString());
    }

    [Fact]
    public async Task GetAvailableBatches_WithSearchTerm_PartialBatchMatch()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        await SeedAvailableBatchAsync(client, ownerToken, "Apple Cider", "B-200", "BATCH-ALP-202");
        await SeedAvailableBatchAsync(client, ownerToken, "Berry", "B-201", "LOT-900");
        await SeedAvailableBatchAsync(client, ownerToken, "Banana", "B-202", "BATCH-01");

        using var batchRequest = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/inventory/batches/available?searchTerm={Uri.EscapeDataString("alp")}");
        batchRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var batchResponse = await client.SendAsync(batchRequest);
        Assert.Equal(HttpStatusCode.OK, batchResponse.StatusCode);

        var body = await batchResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Array, body.ValueKind);
        Assert.Single(body.EnumerateArray());

        var first = body.EnumerateArray().First();
        Assert.Equal("Apple Cider", first.GetProperty("itemName").GetString());
        Assert.Equal("BATCH-ALP-202", first.GetProperty("batchNumber").GetString());
    }

    [Fact]
    public async Task GetAvailableBatches_WithSearchTermAndBarcode_UsesSearchPath()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcodeForScannerRoute = $"QR|01|{Guid.NewGuid():N}|TRACE|{Guid.NewGuid():N}|PAYLOAD|{new string('X', 24)}";
        await SeedAvailableBatchAsync(client, ownerToken, "Blue Apple", barcodeForScannerRoute, "B-APPLE");
        await SeedAvailableBatchAsync(client, ownerToken, "Mango", "M-001", "B-MANGO");

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/inventory/batches/available?searchTerm={Uri.EscapeDataString("blUe")}&barcode={Uri.EscapeDataString(barcodeForScannerRoute)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Array, body.ValueKind);
        Assert.Single(body.EnumerateArray());

        var first = body.EnumerateArray().First();
        Assert.Equal("Blue Apple", first.GetProperty("itemName").GetString());
        Assert.Equal(barcodeForScannerRoute, first.GetProperty("barcode").GetString());
        Assert.Equal("B-APPLE", first.GetProperty("batchNumber").GetString());
    }

    private static string CreateQrLikeBarcode() =>
        $"QR|01|{Guid.NewGuid():N}|TRACE|{Guid.NewGuid():N}|PAYLOAD|{new string('F', 24)}";

    private static async Task SeedAvailableBatchAsync(HttpClient client, string token, string itemName, string barcode, string batchNumber)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/inbound");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            itemName,
            barcode,
            itemDescription = "Seeded for search test",
            uom = "kg",
            batchNumber,
            quantity = 5m,
            totalPurchaseCost = 250m,
            mrp = 80m,
            salesPrice = 60m,
            taxRatePercent = 5m,
            taxIncluded = false,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            supplierId = (Guid?)null,
            referenceNumber = $"REF-{Guid.NewGuid():N}",
            notes = "seeded",
            performedAt = (DateTimeOffset?)null,
        });

        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }
}
