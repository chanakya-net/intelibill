using Intelibill.Tests.Fixtures;
using Intelibill.Domain.Entities;
using Npgsql;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Linq;
using Intelibill.Domain.Enums;
using Intelibill.Api.Controllers;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
namespace Intelibill.Integration.Tests;

public sealed partial class SupplierReturnWorkflowTests
{
    private async Task<object> SalePayload(Guid batchId, decimal quantity)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var batch = await db.InventoryBatches.Include(b => b.Item).SingleAsync(b => b.Id == batchId);
        return new
        {
            idempotencyKey = Guid.NewGuid().ToString(),
            customerName = "Cash customer",
            customerPhone = $"+91{Random.Shared.NextInt64(1000000000, 9999999999)}",
            paymentMethod = 1,
            paidAmount = 120 * quantity,
            dueAmount = 0,
            items = new[] {
            new {
            barcode = batch.Item.Barcode,
            batchNumber = batch.BatchNumber,
            itemName = batch.Item.Name,
            quantity,
            costPrice = 100,
            salesPrice = 120,
            mrp = 150,
            taxRatePercent = 0,
            isPriceIncludingTax = false,
            inventoryBatchId = batchId } }
        };
    }
    [Fact]
    public async Task PartlySoldReceipt_ReturnsOnlyAvailableUnits_AndKeepsSaleCost()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var sale = await JsonAsync(await client.PostAsJsonAsync("/api/sales", await SalePayload(x.Batch, 4)));
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(6, detail.GetProperty("returnableQuantity").GetDecimal());
        await JsonAsync(
            await client.PostAsJsonAsync("/api/supplier-returns", Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString())));
        var after = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(3, after.GetProperty("availableQuantity").GetDecimal());
        Assert.Equal(1000, after.GetProperty("netPayableAmount").GetDecimal());
        Assert.Equal(7, after.GetProperty("netRetainedQuantity").GetDecimal());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var issued = await db.Sales.Include(s => s.Items).SingleAsync(s => s.Id == sale.GetProperty("saleId").GetGuid());
        Assert.Equal(100, issued.Items.Single().CostPrice);
        Assert.Equal(
            -3,
            await db.StockTransactions.Where(
                m => m.InventoryBatchId == x.Batch && m.TransactionType == StockTransactionType.SupplierReturn).SumAsync(m => m.Quantity));
    }
    [Fact]
    public async Task ConsumedThenRestored_RemainsIneligibleForFullReversal()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var sale = await JsonAsync(await client.PostAsJsonAsync("/api/sales", await SalePayload(x.Batch, 1)));
        Guid saleItemId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            saleItemId = (await db.SaleItems.SingleAsync(si => si.SaleId == sale.GetProperty("saleId").GetGuid())).Id;
        }
        await JsonAsync(
            await client.PostAsJsonAsync(
                $"/api/sales/{sale.GetProperty("saleId").GetGuid()}/returns",
                new
                {
                    payoutDestination = (int)ReturnPayoutDestination.Refund,
                    items = new[] { new {
                    saleItemId,
                    quantity = 1,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = 120,
                    notes = "Returned in full" } }
                }));
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(10, detail.GetProperty("availableQuantity").GetDecimal());
        Assert.NotEmpty(detail.GetProperty("reversalEligibilityReasons").EnumerateArray());
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync(
                $"/api/purchase-receipts/{x.Receipt}/reversal",
                new
                {
                    operationKey = Guid.NewGuid().ToString(),
                    reason = "Erroneous receipt",
                    expectedReceiptVersion = detail.GetProperty(
                    "receiptVersion").GetUInt32(),
                    expectedBatchVersion = detail.GetProperty("batchVersion").GetUInt32()
                })).StatusCode);
    }
    [Fact]
    public async Task FreeReceipt_ReversesStockWithNoZeroLedger()
    {
        var x = await SetupAsync(0);
        using var client = x.Client;
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var result = await JsonAsync(
            await client.PostAsJsonAsync(
                $"/api/purchase-receipts/{x.Receipt}/reversal",
                new
                {
                    operationKey = Guid.NewGuid().ToString(),
                    reason = "Free receipt was erroneous",
                    expectedReceiptVersion = detail.GetProperty(
                    "receiptVersion").GetUInt32(),
                    expectedBatchVersion = detail.GetProperty("batchVersion").GetUInt32()
                }));
        Assert.Equal(0, result.GetProperty("lots")[0].GetProperty("effectiveAmount").GetDecimal());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("lots")[0].GetProperty("supplierLedgerEntryId").ValueKind);
    }
    [Theory]
    [InlineData("sale")]
    [InlineData("count")]
    [InlineData("intake")]
    [InlineData("payment")]
    [InlineData("cost")]
    public async Task ShipmentVersusExistingWriter_IndependentContextsPreserveFacts(string writer)
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var (path, payload) = await BuildCompetingWriteAsync(writer, x, detail);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<HttpResponseMessage> Send(string url, object body)
        { await gate.Task; return await client.PostAsJsonAsync(url, body); }
        var shipment = Send(
            "/api/supplier-returns",
            Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString(), 7, 300, writer == "payment"));
        var competing = Send(path, payload);
        gate.SetResult();
        var responses = await Task.WhenAll(shipment, competing);
        await VerifyShipmentRaceAsync(writer, x, responses);
    }

    private async Task<(string path, object payload)> BuildCompetingWriteAsync(
        string writer,
        (HttpClient Client, Guid Supplier, Guid Receipt, Guid Batch) x,
        JsonElement detail)
    {
        string path;
        object payload;
        if (writer == "sale")
        { path = "/api/sales"; payload = await SalePayload(x.Batch, 4); }
        else if (writer == "count")
        {
            path = $"/api/inventory/batches/{x.Batch}/count";
            payload = new
            {
                expectedVersion = detail.GetProperty(
                "batchVersion").GetUInt32(),
                countedQuantity = 8,
                reason = "Counted goods",
                operationKey = Guid.NewGuid().ToString()
            };
        }
        else if (writer == "payment")
        {
            path = $"/api/suppliers/{x.Supplier}/payments";
            payload = new
            {
                amount = 1000,
                paymentDate = BusinessDates.Today,
                operationKey = Guid.NewGuid().ToString(),
                method = "Cash",
                allocations = new[] {
            new {
            targetId = x.Receipt,
            amount = 1000 } }
            };
        }
        else if (writer == "cost")
        {
            path = $"/api/inventory/receipts/{x.Receipt}/cost-corrections";
            payload = new
            {
                expectedVersion = detail.GetProperty(
                "receiptVersion").GetUInt32(),
                revisedTotalCost = 1100,
                reason = "Correct invoice",
                operationKey = Guid.NewGuid().ToString()
            };
        }
        else
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var source = await db.InventoryBatches.Include(b => b.Item).SingleAsync(b => b.Id == x.Batch);
            path = "/api/inventory/inbound";
            payload = new
            {
                itemName = source.Item.Name,
                barcode = source.Item.Barcode,
                uom = "pcs",
                batchNumber = $"New-{Guid.NewGuid():N}",
                quantity = 5,
                totalPurchaseCost = 500,
                mrp = 150,
                salesPrice = 120,
                supplierId = x.Supplier
            };
        }
        return (path, payload);
    }

    private async Task VerifyShipmentRaceAsync(
        string writer,
        (HttpClient Client, Guid Supplier, Guid Receipt, Guid Batch) x,
        HttpResponseMessage[] responses)
    {
        foreach (var response in responses)
        {
            var body = await response.Content.ReadAsStringAsync();
            var refusedAfterShipment = writer == "sale"
                && response.StatusCode == HttpStatusCode.BadRequest && body.Contains("Sale.InsufficientStock", StringComparison.Ordinal);
            Assert.True(
                response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.Conflict || refusedAfterShipment,
                $"{writer}: {response.StatusCode} {body}");
        }
        Assert.Contains(responses, r => r.IsSuccessStatusCode);
        if (writer is "sale" or "count" or "cost")
        {
            Assert.Single(responses, r => r.IsSuccessStatusCode);
        }

        using var verifyScope = _factory.Services.CreateScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sourceReceipt = await verify.PurchaseReceiptValues.SingleAsync(r => r.Id == x.Receipt);
        var aggregate = await verify.Inventory.SingleAsync(stock => stock.ItemId == sourceReceipt.ItemId);
        var movementTotal = await verify.StockTransactions.Where(m => m.ItemId == sourceReceipt.ItemId).SumAsync(m => m.Quantity);
        Assert.Equal(movementTotal, aggregate.Quantity);
        Assert.True(aggregate.Quantity >= 0);
        var batch = await verify.InventoryBatches.SingleAsync(b => b.Id == x.Batch);
        Assert.True(batch.Quantity >= 0);
        Assert.Equal(
            responses[0].IsSuccessStatusCode ? 1 : 0,
            await verify.SupplierReturnLines.CountAsync(l => l.ReceiptValueId == x.Receipt));
        if (writer == "cost")
        {
            Assert.Equal(responses[1].IsSuccessStatusCode ? 1100 : 1000, sourceReceipt.EffectiveTotalCost);
        }
    }

    [Fact]
    public async Task ClosedPostingFence_RefusesShipmentAcceptanceAndReversalWithoutFacts()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var document = await JsonAsync(
            await client.PostAsJsonAsync("/api/supplier-returns", Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString())));
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var receipt = await db.PurchaseReceiptValues.SingleAsync(r => r.Id == x.Receipt);
            var actor = (await db.ShopMemberships.SingleAsync(m => m.ShopId == receipt.ShopId)).UserId;
            var period = await db.PostingPeriods.SingleAsync(p => p.ShopId == receipt.ShopId);
            // Seed a closed fence directly; the close API's not-ended rule is covered separately.
            var closed = period.Close(actor, DateTimeOffset.UtcNow, period.EndDate.AddDays(1), "Closed fixture period");
            Assert.False(closed.IsError);
            db.PostingPeriodEvents.Add(closed.Value);
            await db.SaveChangesAsync();
        }
        detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var id = document.GetProperty("returnId").GetGuid();
        var shipment = await client.PostAsJsonAsync(
            "/api/supplier-returns",
            Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString(), 1, 100));
        Assert.Equal(HttpStatusCode.Conflict, shipment.StatusCode);
        Assert.Contains("PostingPeriod.Closed", await shipment.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var accepted = await client.PostAsJsonAsync(
            $"/api/supplier-returns/{id}/credit",
            new
            {
                operationKey = Guid.NewGuid().ToString(),
                expectedVersion = document.GetProperty(
                "version").GetUInt32(),
                reason = "Agreed credit",
                lines = new[] { new { returnLineId = document.GetProperty(
                    "lines")[0].GetProperty("returnLineId").GetGuid(), acceptedAmount = 300 } }
            });
        Assert.Equal(HttpStatusCode.Conflict, accepted.StatusCode);
        Assert.Contains("PostingPeriod.Closed", await accepted.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var reversed = await client.PostAsJsonAsync(
            $"/api/purchase-receipts/{x.Receipt}/reversal",
            new
            {
                operationKey = Guid.NewGuid().ToString(),
                reason = "Wrong receipt",
                expectedReceiptVersion = detail.GetProperty(
                "receiptVersion").GetUInt32(),
                expectedBatchVersion = detail.GetProperty("batchVersion").GetUInt32()
            });
        Assert.Equal(HttpStatusCode.Conflict, reversed.StatusCode);
        Assert.Contains("PostingPeriod.Closed", await reversed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var after = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(7, after.GetProperty("availableQuantity").GetDecimal());
        Assert.Equal(1000, after.GetProperty("netPayableAmount").GetDecimal());
        Assert.Single(after.GetProperty("returns").EnumerateArray());
        Assert.Empty(after.GetProperty("reversals").EnumerateArray());
    }

    [Fact]
    public async Task OldVoid_ResolvedReceiptDetailShowsZeroPayableWithHistoricalCost()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        await JsonAsync(await client.PostAsJsonAsync($"/api/inventory/batches/{x.Batch}/void", new { }));
        var after = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(0, after.GetProperty("netPayableAmount").GetDecimal());
        Assert.Equal(0, after.GetProperty("outstandingAmount").GetDecimal());
        Assert.Equal(1000, after.GetProperty("effectiveTotalCost").GetDecimal());
    }

    [Fact]
    public async Task OldVoid_DamageThenVoidedAdjustmentCannotBypassSharedEligibility()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var adjustment = await JsonAsync(
            await client.PostAsJsonAsync(
                $"/api/inventory/batches/{x.Batch}/adjust",
                new { direction = 2, reason = 1, quantity = 1, notes = "Damaged stock" }));
        await JsonAsync(
            await client.PostAsJsonAsync(
                $"/api/inventory/adjustments/{adjustment.GetProperty("adjustmentId").GetGuid()}/void",
                new { reason = "Adjustment entered incorrectly" }));
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(10, detail.GetProperty("availableQuantity").GetDecimal());
        var old = await client.PostAsJsonAsync($"/api/inventory/batches/{x.Batch}/void", new { });
        Assert.Equal(HttpStatusCode.Conflict, old.StatusCode);
        var modern = await client.PostAsJsonAsync(
            $"/api/purchase-receipts/{x.Receipt}/reversal",
            new
            {
                operationKey = Guid.NewGuid().ToString(),
                reason = "Wrong receipt",
                expectedReceiptVersion = detail.GetProperty(
                "receiptVersion").GetUInt32(),
                expectedBatchVersion = detail.GetProperty("batchVersion").GetUInt32()
            });
        Assert.Equal(HttpStatusCode.Conflict, modern.StatusCode);
    }

    [Fact]
    public async Task StockInvalidation_IsAfterCommit_ReplaySafe_AndAbsentOnRollback()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var committed = new List<bool>();
        _updates.ObserveCommitted = async shop =>
        {
            await using var connection = new NpgsqlConnection(_factory.MigratorConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                "select (select count(*) from supplier_returns where shop_id=@shop)+(select count(*) from " +
                "purchase_receipt_reversals where shop_id=@shop)",
                connection);
            command.Parameters.AddWithValue("shop", shop);
            committed.Add((long)(await command.ExecuteScalarAsync())! > 0);
        };
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var payload = Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString());
        await JsonAsync(await client.PostAsJsonAsync("/api/supplier-returns", payload));
        var first = await _updates.Queue.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Contains(detail.GetProperty("itemId").GetGuid(), first.Items);
        Assert.All(committed, Assert.True);
        await JsonAsync(await client.PostAsJsonAsync("/api/supplier-returns", payload));
        await _updates.Queue.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                "/api/supplier-returns",
                Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString(), 1, 1001, true))).StatusCode);
        var y = await SetupAsync();
        using var other = y.Client;
        var second = await JsonAsync(await other.GetAsync($"/api/purchase-receipts/{y.Receipt}"));
        await JsonAsync(
            await other.PostAsJsonAsync(
                $"/api/purchase-receipts/{y.Receipt}/reversal",
                new
                {
                    operationKey = Guid.NewGuid().ToString(),
                    reason = "Wrong receipt",
                    expectedReceiptVersion = second.GetProperty(
                    "receiptVersion").GetUInt32(),
                    expectedBatchVersion = second.GetProperty("batchVersion").GetUInt32()
                }));
        await _updates.Queue.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(3, _updates.Count);
        Assert.All(committed, Assert.True);
    }
}
