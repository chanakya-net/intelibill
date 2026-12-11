using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

/// <summary>
/// Proves against PostgreSQL that every stock count, legacy batch correction and receipt void leaves
/// one signed, attributable movement per quantity change, and that per item
/// <c>sum(movements) = inventory.quantity = sum(active batch quantities)</c> holds afterwards.
/// </summary>
/// <remarks>
/// Every assertion about stored rows reads through a fresh context, so it sees what was committed.
/// </remarks>
[Collection("Integration Tests")]
public sealed partial class StockCorrectionInvariantTests : IAsyncLifetime, IDisposable
{
    private static readonly decimal[] ParallelCounts = [9m, 7m];

    // Disarmed unless a test names the count reason whose save should fail.
    private readonly FailingStockCountInterceptor _fault = new();
    private readonly ApiWebApplicationFactory _factory;

    public StockCorrectionInvariantTests(PostgreSqlTestFixture fixture)
    {
        _factory = new(
            fixture,
            services => services.AddSingleton<IInterceptor>(_fault));
    }

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task TenToEight_WritesOutMinusTwo()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 80m);

        var response = await CountAsync(
            client,
            shop.OwnerToken,
            receipt.BatchId,
            await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId),
            8m,
            "Shelf count found two short");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(10m, body.GetProperty("observedQuantity").GetDecimal());
        Assert.Equal(8m, body.GetProperty("countedQuantity").GetDecimal());
        Assert.Equal(-2m, body.GetProperty("delta").GetDecimal());

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var movement = await db.StockTransactions.SingleAsync(
            t => t.InventoryBatchId == receipt.BatchId && t.TransactionType != StockTransactionType.In);
        Assert.Equal(StockTransactionType.Out, movement.TransactionType);
        Assert.Equal(-2m, movement.Quantity);
        Assert.Equal(shop.OwnerId, movement.PerformedBy);
        Assert.Equal(body.GetProperty("stockTransactionId").GetGuid(), movement.Id);

        var adjustment = await db.InventoryAdjustments.SingleAsync(a => a.InventoryBatchId == receipt.BatchId);
        Assert.Equal(InventoryAdjustmentDirection.Decrease, adjustment.Direction);
        Assert.Equal(InventoryAdjustmentReason.StockCountCorrection, adjustment.Reason);
        Assert.Equal(2m, adjustment.Quantity);
        Assert.Equal(10m, adjustment.BatchQuantityBefore);
        Assert.Equal(8m, adjustment.BatchQuantityAfter);
        Assert.Equal(shop.OwnerId, adjustment.PerformedBy);
        Assert.Equal("Shelf count found two short", adjustment.Notes);
        Assert.Equal(movement.ReferenceNumber, adjustment.AdjustmentNumber);

        var count = await db.StockCounts.SingleAsync(c => c.InventoryBatchId == receipt.BatchId);
        Assert.Equal(adjustment.Id, count.InventoryAdjustmentId);
        Assert.Equal(movement.Id, count.StockTransactionId);
        Assert.Equal(shop.OwnerId, count.PerformedBy);
        Assert.Equal("Shelf count found two short", count.Reason);

        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: 8m);
        await AssertPayableAsync(receipt.BatchId, 800m);
    }

    [Fact]
    public async Task EightToTen_WritesInPlusTwo()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 8m, 80m);

        var response = await CountAsync(
            client,
            shop.OwnerToken,
            receipt.BatchId,
            await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId),
            10m,
            "Found two in the back room");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var movements = await db.StockTransactions.Where(
            t => t.InventoryBatchId == receipt.BatchId).OrderBy(t => t.CreatedAt).ToListAsync();
        Assert.Equal(2, movements.Count);
        Assert.Equal(StockTransactionType.In, movements[1].TransactionType);
        Assert.Equal(2m, movements[1].Quantity);

        var adjustment = await db.InventoryAdjustments.SingleAsync(a => a.InventoryBatchId == receipt.BatchId);
        Assert.Equal(InventoryAdjustmentDirection.Increase, adjustment.Direction);
        Assert.Equal(2m, adjustment.Quantity);

        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: 10m);
        await AssertPayableAsync(receipt.BatchId, 640m);
    }

    [Fact]
    public async Task EqualCount_NoPhysicalMovement()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 80m);
        var version = await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId);

        var response = await CountAsync(client, shop.OwnerToken, receipt.BatchId, version, 10m, "Monthly stocktake");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0m, body.GetProperty("delta").GetDecimal());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("stockTransactionId").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("adjustmentId").ValueKind);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.StockTransactions.CountAsync(t => t.InventoryBatchId == receipt.BatchId));
        Assert.False(await db.InventoryAdjustments.AnyAsync(a => a.InventoryBatchId == receipt.BatchId));

        var count = await db.StockCounts.SingleAsync(c => c.InventoryBatchId == receipt.BatchId);
        Assert.Equal(10m, count.ObservedQuantity);
        Assert.Equal(10m, count.CountedQuantity);
        Assert.Null(count.StockTransactionId);
        Assert.Equal(shop.OwnerId, count.PerformedBy);

        // A confirmation is checked against the version it was taken at, so it advances the version
        // and answers the new one: a count racing it from the same screen is refused, not merged.
        var newVersion = await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId);
        Assert.NotEqual(version, newVersion);
        Assert.Equal(newVersion, body.GetProperty("batchVersion").GetUInt32());
        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: 10m);
        await AssertPayableAsync(receipt.BatchId, 800m);
    }

    [Fact]
    public async Task MovementCreationFails_RollsBackAllChanges()
    {
        const string reason = "Count whose audit row fails to save";
        _fault.Arm(reason);
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 80m);
        var version = await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId);

        var response = await CountAsync(client, shop.OwnerToken, receipt.BatchId, version, 7m, reason);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var batch = await db.InventoryBatches.SingleAsync(b => b.Id == receipt.BatchId);
        Assert.Equal(10m, batch.Quantity);
        Assert.Equal(version, batch.Version);
        Assert.Equal(1, await db.StockTransactions.CountAsync(t => t.InventoryBatchId == receipt.BatchId));
        Assert.False(await db.InventoryAdjustments.AnyAsync(a => a.InventoryBatchId == receipt.BatchId));
        Assert.False(await db.StockCounts.AnyAsync(c => c.InventoryBatchId == receipt.BatchId));
        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: 10m);
        await AssertPayableAsync(receipt.BatchId, 800m);
    }

    [Fact]
    public async Task PartlySoldBatch_CannotVoidOriginalReceipt()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 80m);
        await SellAsync(client, shop.OwnerToken, receipt, 4m);

        using (var voidRequest = Authorized(HttpMethod.Post, $"/api/inventory/batches/{receipt.BatchId}/void", shop.OwnerToken))
        {
            var voidResponse = await client.SendAsync(voidRequest);
            Assert.Equal(HttpStatusCode.Conflict, voidResponse.StatusCode);
            var problem = await voidResponse.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Inventory.BatchConsumed", problem.GetProperty("title").GetString());
        }

        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: 6m);
        await AssertPayableAsync(receipt.BatchId, 800m);

        // Disposing of the remaining six is a count to zero: one OUT(-6), the purchase still owed.
        var countResponse = await CountAsync(
            client,
            shop.OwnerToken,
            receipt.BatchId,
            await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId),
            0m,
            "Remaining stock spoiled");
        Assert.Equal(HttpStatusCode.OK, countResponse.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var removal = await db.StockTransactions.SingleAsync(
            t => t.InventoryBatchId == receipt.BatchId && t.ReferenceNumber != null && t.ReferenceNumber.StartsWith("ADJ"));
        Assert.Equal(StockTransactionType.Out, removal.TransactionType);
        Assert.Equal(-6m, removal.Quantity);
        Assert.False((await db.InventoryBatches.SingleAsync(b => b.Id == receipt.BatchId)).IsVoided);
        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: 0m);
        await AssertPayableAsync(receipt.BatchId, 800m);
    }

    [Fact]
    public async Task UnsoldReceipt_VoidRemovesExactlyItsQuantity()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 80m);

        using var voidRequest = Authorized(HttpMethod.Post, $"/api/inventory/batches/{receipt.BatchId}/void", shop.OwnerToken);
        var voidResponse = await client.SendAsync(voidRequest);

        Assert.Equal(HttpStatusCode.OK, voidResponse.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var reversal = await db.StockTransactions.SingleAsync(
            t => t.InventoryBatchId == receipt.BatchId && t.TransactionType == StockTransactionType.Reversal);
        Assert.Equal(-10m, reversal.Quantity);
        Assert.Equal(shop.OwnerId, reversal.PerformedBy);
        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: 0m);
        Assert.Equal(0m, (await db.SupplierLedgerEntries.Where(e => e.BatchId == receipt.BatchId).ToListAsync()).Sum(e => e.Amount));
    }

    [Fact]
    public async Task TwoCountsAgainstSameVersion_OnlyOneCommits()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 80m);
        var version = await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId);

        using var start = new SemaphoreSlim(0, 2);
        var attempts = ParallelCounts.Select(counted => Task.Run(async () =>
        {
            using var parallelClient = CreateClient();
            await start.WaitAsync();
            return await CountAsync(parallelClient, shop.OwnerToken, receipt.BatchId, version, counted, $"Parallel count {counted}");
        })).ToArray();
        start.Release(2);
        var responses = await Task.WhenAll(attempts);

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        var loser = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var problem = await loser.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Inventory.BatchVersionConflict", problem.GetProperty("title").GetString());

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.StockCounts.CountAsync(c => c.InventoryBatchId == receipt.BatchId));
        var batch = await db.InventoryBatches.SingleAsync(b => b.Id == receipt.BatchId);
        Assert.Contains(batch.Quantity, ParallelCounts);
        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: batch.Quantity);
    }

    [Fact]
    public async Task StaleVersionAfterSale_IsRefusedAndNotReapplied()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 80m);
        var versionBeforeSale = await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId);
        await SellAsync(client, shop.OwnerToken, receipt, 1m);

        var response = await CountAsync(client, shop.OwnerToken, receipt.BatchId, versionBeforeSale, 8m, "Count taken before the sale");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Inventory.BatchVersionConflict", problem.GetProperty("title").GetString());
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.StockCounts.AnyAsync(c => c.InventoryBatchId == receipt.BatchId));
        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: 9m);
    }

    [Fact]
    public async Task KeyedCount_ReplaysWithoutSecondMovement()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 80m);
        var version = await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId);
        var key = $"count-{Guid.NewGuid():N}";

        var first = await CountAsync(client, shop.OwnerToken, receipt.BatchId, version, 6m, "Keyed count", key);
        var resend = await CountAsync(client, shop.OwnerToken, receipt.BatchId, version, 6m, "Keyed count", key);
        var changed = await CountAsync(client, shop.OwnerToken, receipt.BatchId, version, 5m, "Keyed count", key);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, resend.StatusCode);
        Assert.Equal(
            (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("stockCountId").GetGuid(),
            (await resend.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("stockCountId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.StockCounts.CountAsync(c => c.InventoryBatchId == receipt.BatchId));
        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: 6m);
    }

    [Fact]
    public async Task Count_RequiresReason()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 80m);

        var response = await CountAsync(
            client,
            shop.OwnerToken,
            receipt.BatchId,
            await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId),
            8m,
            "   ");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: 10m);
    }

    [Fact]
    public async Task Count_AsStaff_IsForbidden()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 80m);
        var version = await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId);
        var staffToken = await AddMemberAndLoginAsync(client, shop.OwnerToken, shop.ShopId, "Staff");

        var response = await CountAsync(client, staffToken, receipt.BatchId, version, 8m, "Staff count");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: 10m);
    }

    [Fact]
    public async Task Count_AsManager_Succeeds()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 80m);
        var version = await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId);
        var managerToken = await AddMemberAndLoginAsync(client, shop.OwnerToken, shop.ShopId, "Manager");

        var response = await CountAsync(client, managerToken, receipt.BatchId, version, 9m, "Manager count");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: 9m);
    }

    [Fact]
    public async Task ThreeDecimalBatch_CanBeCountedToZero()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 2.375m, 80m);

        var response = await CountAsync(
            client,
            shop.OwnerToken,
            receipt.BatchId,
            await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId),
            1.25m,
            "Weighed on the scale");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(-1.125m, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("delta").GetDecimal());

        var removal = await CountAsync(
            client,
            shop.OwnerToken,
            receipt.BatchId,
            await VersionOfAsync(client, shop.OwnerToken, receipt.BatchId),
            0m,
            "Spoiled");
        Assert.Equal(HttpStatusCode.OK, removal.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var adjustments = await db.InventoryAdjustments.Where(
            a => a.InventoryBatchId == receipt.BatchId).OrderBy(a => a.PerformedAt).ToListAsync();
        Assert.Equal(1.125m, adjustments[0].Quantity);
        Assert.Equal(1.25m, adjustments[1].Quantity);
        Assert.Equal(2.375m, adjustments[0].BatchQuantityBefore);
        await AssertReconciledAsync(shop.ShopId, receipt.ItemId, expectedQuantity: 0m);
    }
}
