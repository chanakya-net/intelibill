using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed partial class PurchaseOrderReceivingTests(PostgreSqlTestFixture fixture) : PurchaseOrdersControllerTestBase(fixture)
{
    [Fact]
    public async Task SamePoLine_TwoLots_ReceivesGroupedTotal()
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, token, "Multi lots");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Lots", 10);
        var lots = new[] { Lot(lineId, "A", 4, 40), Lot(lineId, "B", 6, 90) };
        var response = await PostLotsAsync(client, token, poId, lots, Guid.NewGuid());
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var receipt = Assert.Single(body.GetProperty("receipts").EnumerateArray());
        Assert.Equal(2, receipt.GetProperty("lines").GetArrayLength());
        Assert.Equal(
            lots.Select(l => l.ClientLineId).Order(),
            receipt.GetProperty("lines").EnumerateArray().Select(l => (Guid?)l.GetProperty("clientLineId").GetGuid()).Order());
        await AssertPostingAsync(poId, supplier, 1, 2, 10, 130, 1);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var lines = await db.PurchaseOrderReceiptLines.ToListAsync();
        Assert.All(lines, l => { Assert.False(l.TaxIncluded); Assert.True(l.PurchaseTaxIncluded); });
        foreach (var line in lines)
        {
            var value = await db.PurchaseReceiptValues.SingleAsync(v => v.PurchaseOrderReceiptLineId == line.Id);
            Assert.Equal(line.InventoryBatchId, value.InventoryBatchId);
            Assert.Equal(line.Quantity, value.ReceivedQuantity);
            Assert.Equal(line.TotalPurchaseCost, value.OriginalTotalCost);
        }
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task ReceivedLots_AfterSaleAndCostCorrection_PreserveOriginalLineage()
#pragma warning restore CA1506
    {
        using var client = CreateClient();
        var token = await RegisterReceivingOwnerAsync(client);
        var supplier = await CreateSupplierAsync(client, token, "Lineage lots");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Lineage", 10);
        var lots = new[] { Lot(lineId, "A", 4, 40), Lot(lineId, "B", 6, 90) };
        var receiveResponse = await PostLotsAsync(client, token, poId, lots, Guid.NewGuid());
        Assert.True(receiveResponse.IsSuccessStatusCode, await receiveResponse.Content.ReadAsStringAsync());
        var original = await receiveResponse.Content.ReadFromJsonAsync<JsonElement>();
        var originalLines = original.GetProperty("receipts")[0].GetProperty("lines").Clone();
        var originalA = originalLines.EnumerateArray().Single(l => l.GetProperty("clientLineId").GetGuid() == lots[0].ClientLineId);
        var batchA = originalA.GetProperty("inventoryBatchId").GetGuid();
        Guid valueId;
        uint version;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var value = await db.PurchaseReceiptValues.SingleAsync(v => v.InventoryBatchId == batchA);
            valueId = value.Id;
            version = value.Version;
            var batch = await db.InventoryBatches.Include(b => b.Item).SingleAsync(b => b.Id == batchA);
            batch.Item.UpdateTaxDefaults("1006", batch.Item.DefaultTaxRatePercent, batch.Item.DefaultTaxIncluded);
            await db.SaveChangesAsync();
        }
        using (var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales"))
        {
            await VerifyRecordedLotSaleAsync(client, token, lots, batchA, saleRequest);
        }
        using (var correctionRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/receipts/{valueId}/cost-corrections"))
        {
            await VerifyLotCostCorrectionAsync(client, token, version, correctionRequest);
        }
        using var detailRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/purchase-orders/{poId}");
        detailRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var detailResponse = await client.SendAsync(detailRequest);
        detailResponse.EnsureSuccessStatusCode();
        var detail = await detailResponse.Content.ReadFromJsonAsync<JsonElement>();
        // Whole immutable history rows include receipt/client/PO/item/batch/movement IDs and all original amounts.
        var currentLines = detail.GetProperty("receipts")[0].GetProperty("lines");
        Assert.Equal(originalLines.GetArrayLength(), currentLines.GetArrayLength());
        foreach (var before in originalLines.EnumerateArray())
        {
            var after = currentLines.EnumerateArray().Single(
                l => l.GetProperty("receiptLineId").GetGuid() == before.GetProperty("receiptLineId").GetGuid());
            foreach (var property in before.EnumerateObject())
            {
                // These are current commercial projections added after immutable receiving.
                if (property.Name is "receiptValueId"
                    or "receiptVersion"
                    or "batchVersion"
                    or "returnedQuantity"
                    or "reversedQuantity"
                    or "netRetainedQuantity")
                {
                    continue;
                }

                var current = after.GetProperty(property.Name);
                if (property.Value.ValueKind == JsonValueKind.Number)
                {
                    Assert.Equal(property.Value.GetDecimal(), current.GetDecimal());
                }
                else
                {
                    Assert.Equal(property.Value.GetRawText(), current.GetRawText());
                }
            }
        }
        await VerifyStoredReceiptLineageAsync(lineId, lots, valueId);
    }

    private static async Task<string> RegisterReceivingOwnerAsync(HttpClient client)
    {
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var shopId = await GetShopIdFromTokenAsync(client, token);
        using (var profileRequest = new HttpRequestMessage(HttpMethod.Put, $"/api/shops/{shopId}/tax-profile"))
        {
            profileRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            profileRequest.Content = JsonContent.Create(
                new { stateCode = "29", taxRegime = "Regular", eInvoiceStatus = "BelowThreshold", gstNumber = TestTaxProfile.NewGstin() });
            var profileResponse = await client.SendAsync(profileRequest);
            Assert.True(profileResponse.IsSuccessStatusCode, await profileResponse.Content.ReadAsStringAsync());
        }
        return token;
    }

    private static async Task VerifyRecordedLotSaleAsync(
        HttpClient client,
        string token,
        Api.Controllers.ReceivePurchaseOrderLineRequest[] lots,
        Guid batchA,
        HttpRequestMessage saleRequest)
    {
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"lot-sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Walk-in",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 42m,
            dueAmount = 0m,
            items = new[] { new { barcode = lots[0].Barcode, batchNumber = "A", itemName = "Lineage",
                quantity = 2m, costPrice = 10m, salesPrice = 20m, mrp = 30m,
                taxRatePercent = 5m, isPriceIncludingTax = false, inventoryBatchId = batchA } },
        });
        var saleResponse = await client.SendAsync(saleRequest);
        Assert.True(saleResponse.IsSuccessStatusCode, await saleResponse.Content.ReadAsStringAsync());
    }

    private static async Task VerifyLotCostCorrectionAsync(
        HttpClient client,
        string token,
        uint version,
        HttpRequestMessage correctionRequest)
    {
        correctionRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        correctionRequest.Content = JsonContent.Create(new
        {
            expectedVersion = version,
            revisedTotalCost = 44m,
            reason = "Supplier invoice correction",
            operationKey = $"lot-correction-{Guid.NewGuid():N}"
        });
        var correctionResponse = await client.SendAsync(correctionRequest);
        Assert.True(correctionResponse.IsSuccessStatusCode, await correctionResponse.Content.ReadAsStringAsync());
    }

    private async Task VerifyStoredReceiptLineageAsync(
        Guid lineId,
        Api.Controllers.ReceivePurchaseOrderLineRequest[] lots,
        Guid valueId)
    {
        await using var verifyScope = _factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = await verifyDb.PurchaseOrderReceiptLines.AsNoTracking().ToListAsync();
        Assert.Equal(2, rows.Count);
        foreach (var lot in lots)
        {
            var row = rows.Single(r => r.ClientLineId == lot.ClientLineId);
            Assert.Equal(lineId, row.PurchaseOrderLineId);
            Assert.Equal(lot.Quantity, row.Quantity);
            Assert.Equal(lot.TotalPurchaseCost, row.TotalPurchaseCost);
            var stock = await verifyDb.StockTransactions.SingleAsync(t => t.Id == row.StockTransactionId);
            Assert.Equal(row.InventoryBatchId, stock.InventoryBatchId);
            Assert.Equal(row.Quantity, stock.Quantity);
            var batch = await verifyDb.InventoryBatches.SingleAsync(b => b.Id == row.InventoryBatchId);
            Assert.Equal(lot.Quantity, batch.OriginalQuantity);
            Assert.Equal(lot.BatchNumber == "A" ? 2m : 6m, batch.Quantity);
            var value = await verifyDb.PurchaseReceiptValues.SingleAsync(v => v.PurchaseOrderReceiptLineId == row.Id);
            Assert.Equal(row.InventoryBatchId, value.InventoryBatchId);
            Assert.Equal(row.Quantity, value.ReceivedQuantity);
            Assert.Equal(lot.TotalPurchaseCost, value.OriginalTotalCost);
            Assert.Equal(lot.BatchNumber == "A" ? 44m : 90m, value.EffectiveTotalCost);
        }
        var adjustment = Assert.Single(await verifyDb.PurchaseReceiptCostAdjustments.ToListAsync());
        Assert.Equal(valueId, adjustment.PurchaseReceiptValueId);
        Assert.Equal(4m, adjustment.Delta);
        Assert.Equal(1, await verifyDb.SupplierLedgerEntries.CountAsync(e => e.EntryType == SupplierLedgerEntryType.CostAdjusted));
        Assert.Equal(1, await verifyDb.Sales.CountAsync());
    }

    [Fact]
    public async Task GroupedOverRemaining_RejectsAllRowsWithoutWrites()
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, token, "Over lots");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Over lots", 10);
        var lots = new[] { Lot(lineId, "A", 6, 40), Lot(lineId, "B", 6, 90) };
        var response = await PostLotsAsync(client, token, poId, lots, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var rows = problem.GetProperty("rowErrors").EnumerateArray().ToArray();
        Assert.Equal(2, rows.Length);
        Assert.All(rows, row =>
        {
            Assert.Equal("quantity", row.GetProperty("field").GetString());
            Assert.Equal("PurchaseOrder.ReceiptQuantityOverRemaining", row.GetProperty("code").GetString());
        });
        Assert.Equal(lots.Select(l => l.ClientLineId), rows.Select(r => (Guid?)r.GetProperty("clientLineId").GetGuid()));
        Assert.Equal(0, rows[0].GetProperty("lineIndex").GetInt32());
        Assert.Equal(1, rows[1].GetProperty("lineIndex").GetInt32());
        await AssertPostingAsync(poId, supplier, 0, 0, 0, 0, 0);
    }

    [Fact]
    public async Task SecondLotProcessorFailure_RollsBackEverything()
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, token, "Rollback lots");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Rollback lots", 11);
        // Existing B forces a failure inside the second processor invocation, after A has staged its stock/payable.
        (await PostLotsAsync(client, token, poId, [Lot(lineId, "B", 1, 10)])).EnsureSuccessStatusCode();
        var second = Lot(lineId, "B", 6, 90);
        var response = await PostLotsAsync(client, token, poId, [Lot(lineId, "A", 4, 40), second], Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var row = Assert.Single(problem.GetProperty("rowErrors").EnumerateArray());
        Assert.Equal(second.ClientLineId, row.GetProperty("clientLineId").GetGuid());
        Assert.Equal(1, row.GetProperty("lineIndex").GetInt32());
        Assert.Equal("batchNumber", row.GetProperty("field").GetString());
        await AssertPostingAsync(poId, supplier, 1, 1, 1, 10, 0);
    }

    [Fact]
    public async Task SameKeyConcurrent_PostsOnce()
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, token, "Same key");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Same key", 10);
        var lots = new[] { Lot(lineId, "A", 4, 40), Lot(lineId, "B", 6, 90) };
        var operation = Guid.NewGuid();
        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            using var parallelClient = CreateClient();
            var response = await PostLotsAsync(parallelClient, token, poId, lots, operation);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }));
        Assert.All(responses, response => Assert.True(JsonElement.DeepEquals(responses[0], response)));
        await AssertPostingAsync(poId, supplier, 1, 2, 10, 130, 1);
    }

    [Fact]
    public async Task DifferentKeys_FinalQuantity_OnlyOnePosts()
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, token, "Different keys");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Different keys", 10);
        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(async i =>
        {
            using var parallelClient = CreateClient();
            return await PostLotsAsync(parallelClient, token, poId, [Lot(lineId, $"A-{i}", 10, 130)], Guid.NewGuid());
        }));
        Assert.Single(responses, r => r.IsSuccessStatusCode);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.BadRequest);
        await AssertPostingAsync(poId, supplier, 1, 1, 10, 130, 1);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task LostResponse_ReplayAndLookup_AfterPoAndPeriodClose()
#pragma warning restore CA1506
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, token, "Recovery");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Recovery", 11);
        var lots = new[] { Lot(lineId, "A", 4, 40), Lot(lineId, "B", 6, 90) };
        var operation = Guid.NewGuid();
        var today = BusinessDates.Today;
        var month = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        var at = new DateTimeOffset(month.Year, month.Month, 2, 12, 0, 0, TimeSpan.Zero);
        var posted = await PostLotsAsync(client, token, poId, lots, operation, at);
        posted.EnsureSuccessStatusCode();
        var original = await posted.Content.ReadFromJsonAsync<JsonElement>();
        using (var close = new HttpRequestMessage(HttpMethod.Post, $"/api/purchase-orders/{poId}/close"))
        {
            close.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            close.Content = JsonContent.Create(new { reason = "Finished receiving" });
            (await client.SendAsync(close)).EnsureSuccessStatusCode();
        }
        using (var close = new HttpRequestMessage(HttpMethod.Post, $"/api/posting-periods/{month:yyyy-MM}/close"))
        {
            close.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            close.Content = JsonContent.Create(new { reason = "Month finished", operationKey = Guid.NewGuid().ToString() });
            (await client.SendAsync(close)).EnsureSuccessStatusCode();
        }
        var replay = await PostLotsAsync(client, token, poId, lots, operation, at);
        replay.EnsureSuccessStatusCode();
        Assert.True(JsonElement.DeepEquals(original, await replay.Content.ReadFromJsonAsync<JsonElement>()));
        using var lookupRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/financial-operations/purchase-order-receipt/{operation:D}");
        lookupRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var lookup = await client.SendAsync(lookupRequest);
        lookup.EnsureSuccessStatusCode();
        var found = await lookup.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(poId, found.GetProperty("targetId").GetGuid());
        Assert.Equal(operation.ToString("D"), found.GetProperty("operationKey").GetString());
        Assert.True(JsonElement.DeepEquals(original, found.GetProperty("response")));
        await AssertPostingAsync(poId, supplier, 1, 2, 10, 130, 1);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var stored = await db.OperationReceipts.SingleAsync(r => r.OperationType == FinancialOperationType.PurchaseOrderReceipt);
        using var payload = JsonDocument.Parse(stored.ResponseBody!);
        Assert.True(JsonElement.DeepEquals(original, payload.RootElement));
        Assert.False(payload.RootElement.TryGetProperty("value", out _));
    }

    [Fact]
    public async Task SameKeyChangedPayload_Conflicts()
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, token, "Mismatch");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Mismatch", 10);
        var lot = Lot(lineId, "A", 10, 130);
        var operation = Guid.NewGuid();
        (await PostLotsAsync(client, token, poId, [lot], operation)).EnsureSuccessStatusCode();
        var changed = await PostLotsAsync(client, token, poId, [lot with { TotalPurchaseCost = 131 }], operation);
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        var problem = await changed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Operation.PayloadMismatch", problem.GetProperty("title").GetString());
        await AssertPostingAsync(poId, supplier, 1, 1, 10, 130, 1);
    }

    [Theory]
    [InlineData("duplicate-lot")]
    [InlineData("duplicate-client")]
    [InlineData("foreign-line")]
    public async Task InvalidLots_RejectWithRowIdentityAndNoEffects(string scenario)
    {
        using var client = CreateClient();
        var token = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, token, "Invalid lots");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, token, supplier, "Invalid lots", 10);
        var a = Lot(lineId, "A", 4, 40);
        var b = Lot(lineId, "B", 6, 90);
        b = scenario switch
        {
            "duplicate-lot" => b with { BatchNumber = " A " },
            "duplicate-client" => b with
            {
                ClientLineId = a.ClientLineId
            },
            _ => b with
            {
                PurchaseOrderLineId = Guid.NewGuid()
            }
        };
        var response = await PostLotsAsync(client, token, poId, [a, b], Guid.NewGuid());
        Assert.False(response.IsSuccessStatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        if (scenario == "duplicate-client")
        {
            // Validation middleware's established paths identify the frozen request rows.
            Assert.Contains("Lines[1].ClientLineId", problem.GetRawText());
        }
        else
        {
            var rows = problem.GetProperty("rowErrors").EnumerateArray().ToArray();
            Assert.Contains(
                rows,
                row => row.GetProperty("clientLineId").GetGuid() == b.ClientLineId && row.GetProperty("lineIndex").GetInt32() == 1);
            if (scenario == "duplicate-lot")
            {
                Assert.Equal(2, rows.Length);
            }
        }
        await AssertPostingAsync(poId, supplier, 0, 0, 0, 0, 0);
    }

    [Fact]
    public async Task CrossShopKey_DoesNotLeak()
    {
        using var client = CreateClient();
        var tokenA = await CreateShopAsync(client, await RegisterAsync(client));
        var supplierA = await CreateSupplierAsync(client, tokenA, "Shop A supplier");
        var a = await CreatePlacedSingleLinePoAsync(client, tokenA, supplierA, "Shop A");
        var operation = Guid.NewGuid();
        var lot = Lot(a.LineId, "A", 1, 10);
        (await PostLotsAsync(client, tokenA, a.PurchaseOrderId, [lot], operation)).EnsureSuccessStatusCode();
        var tokenB = await CreateShopAsync(client, await RegisterAsync(client));
        using (var lookup = new HttpRequestMessage(HttpMethod.Get, $"/api/financial-operations/purchase-order-receipt/{operation:D}"))
        {
            lookup.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
            Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(lookup)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await PostLotsAsync(client, tokenB, a.PurchaseOrderId, [lot], operation)).StatusCode);
        var supplierB = await CreateSupplierAsync(client, tokenB, "Shop B supplier");
        var b = await CreatePlacedSingleLinePoAsync(client, tokenB, supplierB, "Shop B");
        var postedB = await PostLotsAsync(client, tokenB, b.PurchaseOrderId, [Lot(b.LineId, "B", 1, 20)], operation);
        postedB.EnsureSuccessStatusCode();
        var body = await postedB.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(b.PurchaseOrderId, body.GetProperty("purchaseOrderId").GetGuid());
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(2, await db.OperationReceipts.CountAsync(r => r.OperationType == FinancialOperationType.PurchaseOrderReceipt));
        Assert.Equal(2, await db.PurchaseOrderReceipts.CountAsync());
        Assert.Equal(30, await db.SupplierLedgerEntries.SumAsync(e => e.Amount));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StaffOrRevokedMember_CannotReplay(bool revoked)
    {
        using var client = CreateClient();
        var owner = await CreateShopAsync(client, await RegisterAsync(client));
        var supplier = await CreateSupplierAsync(client, owner, "Authority supplier");
        var (poId, lineId) = await CreatePlacedSingleLinePoAsync(client, owner, supplier, "Authority");
        var shopId = await GetShopIdFromTokenAsync(client, owner);
        var user = await AddUserAsync(client, owner, shopId, revoked ? "Manager" : "Staff");
        var memberToken = await LoginAsync(client, user.Email, user.Password);
        var operation = Guid.NewGuid();
        var lot = Lot(lineId, "A", 1, 10);
        (await PostLotsAsync(client, owner, poId, [lot], operation)).EnsureSuccessStatusCode();
        if (revoked)
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var member = await db.Users.SingleAsync(u => u.Email == user.Email);
            var membership = await db.ShopMemberships.SingleAsync(m => m.UserId == member.Id && m.ShopId == shopId);
            membership.ChangeAuthority(ShopRole.Manager, MembershipStatus.Removed);
            await db.SaveChangesAsync();
        }
        var retry = await PostLotsAsync(client, memberToken, poId, [lot], operation);
        Assert.Equal(revoked ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden, retry.StatusCode);
        using var lookup = new HttpRequestMessage(HttpMethod.Get, $"/api/financial-operations/purchase-order-receipt/{operation:D}");
        lookup.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
        Assert.Equal(revoked ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden, (await client.SendAsync(lookup)).StatusCode);
        await AssertPostingAsync(poId, supplier, 1, 1, 1, 10, 1);
    }
}
