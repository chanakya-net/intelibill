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

public sealed partial class InventoryControllerTests
{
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

        await VerifyStoredInboundBatchesAsync(sharedBarcode);
    }

    private async Task VerifyStoredInboundBatchesAsync(string sharedBarcode)
    {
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
        var first = Assert.Single(body.EnumerateArray());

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
        var first = Assert.Single(body.EnumerateArray());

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
            $"/api/inventory/batches/available?searchTerm={Uri.EscapeDataString("blUe")}&" +
            $"barcode={Uri.EscapeDataString(barcodeForScannerRoute)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Array, body.ValueKind);
        var first = Assert.Single(body.EnumerateArray());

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
