using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class PurchaseOrderReceivingTests
{
    [Theory]
    [InlineData("cost", "Lines[1].TotalPurchaseCost")]
    [InlineData("tax", "Lines[1].TaxRatePercent")]
    [InlineData("client-empty", "Lines[1].ClientLineId")]
    public async Task InvalidScalarOrClientId_RejectsWithIndexedValidationAndNoEffects(string scenario, string path)
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, token, "Scalar supplier");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Scalar", 10);
        var b = Lot(lineId, "B", 6, 90);
        b = scenario switch
        {
            "cost" => b with { TotalPurchaseCost = -1 },
            "tax" => b with { TaxRatePercent = 101 },
            _ => b with
            {
                ClientLineId = Guid.Empty
            }
        };
        var response = await PostLotsAsync(client, token, poId, [Lot(lineId, "A", 4, 40), b], Guid.NewGuid());
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains(path, json);
        await AssertPostingAsync(poId, supplier, 0, 0, 0, 0, 0);
    }

    [Fact]
    public async Task ForeignShopItemOnOrder_RejectsBeforeProcessingAnyLot()
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, token, "Foreign item supplier");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Foreign item", 10);
        var foreignToken = await CreateShopAsync(client, await RegisterAsync(client));
        var foreignItem = await CreateItemAsync(client, foreignToken, "Foreign item");
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlAsync($"UPDATE purchase_order_lines SET item_id = {foreignItem} WHERE id = {lineId}");
        }
        var lot = Lot(lineId, "A", 10, 130);
        var response = await PostLotsAsync(client, token, poId, [lot], Guid.NewGuid());
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var error = Assert.Single(body.GetProperty("rowErrors").EnumerateArray());
        Assert.Equal("PurchaseOrder.LineItemNotFound", error.GetProperty("code").GetString());
        Assert.Equal(lot.ClientLineId, error.GetProperty("clientLineId").GetGuid());
        Assert.Equal(0, error.GetProperty("lineIndex").GetInt32());
        await AssertPostingAsync(poId, supplier, 0, 0, 0, 0, 0);
    }

    [Fact]
    public async Task LegacyRequestWithoutIds_StillReceives()
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, token, "Legacy supplier");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Legacy");
        using var request = CreateReceiveRequest(token, poId, lineId, "LEGACY");
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var row = body.GetProperty("receipts")[0].GetProperty("lines")[0];
        Assert.Equal(row.GetProperty("receiptLineId").GetGuid(), row.GetProperty("clientLineId").GetGuid());
        await AssertPostingAsync(poId, supplier, 1, 1, 1, 10, 0);
    }

    [Fact]
    public async Task FractionalWireQuantity_IsRejectedWithoutWrites()
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, token, "Whole quantity");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Whole quantity");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{poId}/receipts");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(
            new
            {
                operationId = Guid.NewGuid(),
                lines = new[] { new {
                purchaseOrderLineId = lineId,
                clientLineId = Guid.NewGuid(),
                barcode = "PRODUCT",
                batchNumber = "A",
                quantity = 0.5m,
                totalPurchaseCost = 10m,
                mrp = 20m,
                salesPrice = 15m,
                taxRatePercent = 5m } }
            });
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(request)).StatusCode);
        await AssertPostingAsync(poId, supplier, 0, 0, 0, 0, 0);
    }

    [Fact]
    public async Task ZeroCostBonusLots_ReceiveStockWithoutPayable()
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, token, "Bonus stock");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Bonus", 10);
        var response = await PostLotsAsync(client, token, poId,
            [Lot(lineId, "A", 4, 0), Lot(lineId, "a", 6, 0) with { TaxIncluded = true, PurchaseTaxIncluded = false }], Guid.NewGuid());
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        await AssertPostingAsync(poId, supplier, 1, 2, 10, 0, 1);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(0, await db.SupplierLedgerEntries.CountAsync());
        var lower = await db.InventoryBatches.SingleAsync(b => b.BatchNumber == "a");
        Assert.True(lower.TaxIncluded);
        Assert.False(lower.PurchaseTaxIncluded);
    }

    [Fact]
    public async Task ReceivePurchaseOrder_AsOwner_PersistsLinkedInventoryReceiptAndPartialStatus()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Receive Supplier");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, ownerToken, supplierId, "Partial", expectedQuantity: 2);

        using var receiveRequest = CreateReceiveRequest(ownerToken, poId, lineId, $"B-{Guid.NewGuid():N}", quantity: 1);
        var receiveResponse = await client.SendAsync(receiveRequest);

        receiveResponse.EnsureSuccessStatusCode();
        var body = await receiveResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PartiallyReceived", body.GetProperty("status").GetString());
        Assert.Equal(1, body.GetProperty("lines")[0].GetProperty("receivedQuantity").GetInt32());
        Assert.Equal(1, body.GetProperty("receipts").GetArrayLength());

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var receipt = await db.PurchaseOrderReceipts
            .Include(r => r.Lines)
            .SingleAsync(r => r.PurchaseOrderId == poId);
        var receiptLine = Assert.Single(receipt.Lines);
        Assert.Equal(lineId, receiptLine.PurchaseOrderLineId);
        Assert.Equal(10m, receiptLine.TotalPurchaseCost);

        var batch = await db.InventoryBatches.SingleAsync(b => b.Id == receiptLine.InventoryBatchId);
        Assert.Equal(1m, batch.Quantity);
        Assert.Equal(10m, batch.CostPrice);
        Assert.Equal(supplierId, batch.SupplierId);

        var transaction = await db.StockTransactions.SingleAsync(t => t.Id == receiptLine.StockTransactionId);
        Assert.Equal(batch.Id, transaction.InventoryBatchId);
        Assert.Equal(StockTransactionType.In, transaction.TransactionType);
        Assert.Equal(1m, transaction.Quantity);

        var ledgerEntry = await db.SupplierLedgerEntries.SingleAsync(e => e.BatchId == batch.Id);
        Assert.Equal(SupplierLedgerEntryType.GoodsReceived, ledgerEntry.EntryType);
        Assert.Equal(receiptLine.TotalPurchaseCost, ledgerEntry.Amount);
        Assert.Equal(supplierId, ledgerEntry.SupplierId);

        var inventory = await db.Inventory.SingleAsync(i => i.ItemId == batch.ItemId && i.ShopId == batch.ShopId);
        Assert.Equal(receiptLine.Quantity, inventory.Quantity);

        var receiptValue = await db.PurchaseReceiptValues.SingleAsync(r => r.InventoryBatchId == batch.Id);
        Assert.Equal(PurchaseReceiptSource.PurchaseOrder, receiptValue.Source);
        Assert.Equal(receiptLine.Id, receiptValue.PurchaseOrderReceiptLineId);
        Assert.Equal(receiptLine.TotalPurchaseCost, receiptValue.OriginalTotalCost);
        Assert.Equal(supplierId, receiptValue.SupplierId);
    }

    [Fact]
    public async Task ReceivePurchaseOrder_WithMultipleLines_PersistsOneAtomicReceiptAndReceivedStatus()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Multi Receive Supplier");
        var (poId, firstLineId, secondLineId) = await CreatePlacedTwoLinePoAsync(client, ownerToken, supplierId, "Multi");

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{poId}/receipts");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            referenceNumber = "REF-MULTI",
            notes = "Received via test",
            lines = new[]
            {
                new {
                    purchaseOrderLineId = firstLineId,
                    barcode = $"IT-{firstLineId:N}",
                    batchNumber = $"B-{Guid.NewGuid():N}",
                    quantity = 1,
                    totalPurchaseCost = 10m,
                    mrp = 12m,
                    salesPrice = 11m,
                    taxRatePercent = 5m,
                    taxIncluded = false,
                    purchaseTaxIncluded = false,
                    expiryDate = (DateOnly?)null,
                    manufacturingDate = (DateOnly?)null },
                new {
                    purchaseOrderLineId = secondLineId,
                    barcode = $"IT-{secondLineId:N}",
                    batchNumber = $"B-{Guid.NewGuid():N}",
                    quantity = 1,
                    totalPurchaseCost = 20m,
                    mrp = 24m,
                    salesPrice = 22m,
                    taxRatePercent = 5m,
                    taxIncluded = false,
                    purchaseTaxIncluded = false,
                    expiryDate = (DateOnly?)null,
                    manufacturingDate = (DateOnly?)null },
            },
        });

        var response = await client.SendAsync(request);

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Received", body.GetProperty("status").GetString());
        Assert.Equal(1, body.GetProperty("receipts").GetArrayLength());
        Assert.Equal(2, body.GetProperty("receipts")[0].GetProperty("lines").GetArrayLength());

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.PurchaseOrderReceipts.CountAsync(r => r.PurchaseOrderId == poId));
        Assert.Equal(2, await db.PurchaseOrderReceiptLines.CountAsync());
        Assert.Equal(2, await db.InventoryBatches.CountAsync());
        Assert.Equal(2, await db.StockTransactions.CountAsync());
    }

    [Fact]
    public async Task ReceivePurchaseOrder_WhenSecondLineInvalid_PersistsNoReceiptSideEffects()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Atomic Receive Supplier");
        var (poId, firstLineId, secondLineId) = await CreatePlacedTwoLinePoAsync(client, ownerToken, supplierId, "Atomic");

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{poId}/receipts");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(new
        {
            lines = new[]
            {
                new {
                    purchaseOrderLineId = firstLineId,
                    barcode = $"IT-{firstLineId:N}",
                    batchNumber = $"B-{Guid.NewGuid():N}",
                    quantity = 1,
                    totalPurchaseCost = 10m,
                    mrp = 12m,
                    salesPrice = 11m,
                    taxRatePercent = 5m,
                    taxIncluded = false,
                    purchaseTaxIncluded = false,
                    expiryDate = (DateOnly?)null,
                    manufacturingDate = (DateOnly?)null },
                new {
                    purchaseOrderLineId = secondLineId,
                    barcode = $"IT-{secondLineId:N}",
                    batchNumber = $"B-{Guid.NewGuid():N}",
                    quantity = 2,
                    totalPurchaseCost = 20m,
                    mrp = 24m,
                    salesPrice = 22m,
                    taxRatePercent = 5m,
                    taxIncluded = false,
                    purchaseTaxIncluded = false,
                    expiryDate = (DateOnly?)null,
                    manufacturingDate = (DateOnly?)null },
            },
        });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(0, await db.PurchaseOrderReceipts.CountAsync(r => r.PurchaseOrderId == poId));
        Assert.Equal(0, await db.InventoryBatches.CountAsync());
        Assert.Equal(0, await db.StockTransactions.CountAsync());
        Assert.All(
            await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == poId).ToListAsync(),
            line => Assert.Equal(0, line.ReceivedQuantity));
    }

    [Fact]
    public async Task ReceivePurchaseOrder_AsStaff_ReturnsForbidden()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Staff Receive Supplier");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, ownerToken, supplierId, "Staff");
        var (staffEmail, staffPassword) = await AddStaffAsync(client, ownerToken, shopId);
        var staffToken = await LoginAsync(client, staffEmail, staffPassword);

        using var request = CreateReceiveRequest(staffToken, poId, lineId, $"B-{Guid.NewGuid():N}");
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ReceivePurchaseOrder_WhenOverRemaining_ReturnsBadRequestAndNoSideEffects()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Over Receive Supplier");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, ownerToken, supplierId, "Over", expectedQuantity: 1);

        using var request = CreateReceiveRequest(ownerToken, poId, lineId, $"B-{Guid.NewGuid():N}", quantity: 2);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(0, await db.PurchaseOrderReceipts.CountAsync(r => r.PurchaseOrderId == poId));
        Assert.Equal(0, await db.InventoryBatches.CountAsync());
        Assert.Equal(0, await db.StockTransactions.CountAsync());
    }

    [Fact]
    public async Task ReceivePurchaseOrder_WhenDuplicateBatch_RollsBackReceiptAndPoQuantity()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Duplicate Supplier");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, ownerToken, supplierId, "Duplicate", expectedQuantity: 2);
        var batchNumber = $"B-{Guid.NewGuid():N}";

        using var first = CreateReceiveRequest(ownerToken, poId, lineId, batchNumber, quantity: 1);
        (await client.SendAsync(first)).EnsureSuccessStatusCode();
        using var duplicate = CreateReceiveRequest(ownerToken, poId, lineId, batchNumber, quantity: 1);
        var duplicateResponse = await client.SendAsync(duplicate);

        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var line = await db.PurchaseOrderLines.SingleAsync(l => l.Id == lineId);
        Assert.Equal(1, line.ReceivedQuantity);
        Assert.Equal(1, await db.PurchaseOrderReceipts.CountAsync(r => r.PurchaseOrderId == poId));
        Assert.Equal(1, await db.InventoryBatches.CountAsync());
        Assert.Equal(1, await db.StockTransactions.CountAsync());
    }

    [Fact]
    public async Task ReceivePurchaseOrder_WhenFinalLineReceived_ReturnsReceivedStatus()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Full Receive Supplier");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, ownerToken, supplierId, "Full");

        using var request = CreateReceiveRequest(ownerToken, poId, lineId, $"B-{Guid.NewGuid():N}");
        var response = await client.SendAsync(request);

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Received", body.GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"lines":null}""")]
    [InlineData("""{"lines":[]}""")]
    [InlineData(
        "{\"lines\":[{\"purchaseOrderLineId\":\"00000000-0000-0000-0000-000000000001\",\"batchNumber\":\"B-1\"," +
        "\"quantity\":1,\"totalPurchaseCost\":10,\"mrp\":12,\"salesPrice\":11,\"taxRatePercent\":5," +
        "\"taxIncluded\":false," +
        "\"purchaseTaxIncluded\":false},{\"purchaseOrderLineId\":\"00000000-0000-0000-0000-000000000001\"," +
        "\"batchNumber\":\"B-2\",\"quantity\":1,\"totalPurchaseCost\":10,\"mrp\":12,\"salesPrice\":11," +
        "\"taxRatePercent\":5,\"taxIncluded\":false,\"purchaseTaxIncluded\":false}]}")]
    public async Task ReceivePurchaseOrder_WhenMalformedLinePayload_ReturnsBadRequest(string json)
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var supplierId = await CreateSupplierAsync(client, ownerToken, "Malformed Supplier");
        var (poId, _) = await CreatePlacedSingleLinePoAsync(client, ownerToken, supplierId, $"Malformed-{Guid.NewGuid():N}");

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{poId}/receipts");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ReceivePurchaseOrder_ConcurrentReceives_OnlyOneConsumesRemainingQuantity()
    {
        using var setupClient = CreateClient();
        var ownerToken = await CreateShopAsync(setupClient, await RegisterAsync(setupClient));
        var supplierId = await CreateSupplierAsync(setupClient, ownerToken, "Concurrent Receive Supplier");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(setupClient, ownerToken, supplierId, "Concurrent");

        var responses = await Task.WhenAll(Enumerable.Range(1, 2).Select(async index =>
        {
            using var client = CreateClient();
            using var request = CreateReceiveRequest(ownerToken, poId, lineId, $"B-{Guid.NewGuid():N}-{index}");
            return await client.SendAsync(request);
        }));

        Assert.Equal(1, responses.Count(response => response.IsSuccessStatusCode));
        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.BadRequest));

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var line = await db.PurchaseOrderLines.SingleAsync(l => l.Id == lineId);
        Assert.Equal(1, line.ReceivedQuantity);
        Assert.Equal(1, await db.PurchaseOrderReceipts.CountAsync(r => r.PurchaseOrderId == poId));
        Assert.Equal(1, await db.InventoryBatches.CountAsync());
        Assert.Equal(1, await db.StockTransactions.CountAsync());
    }
}
