using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

/// <summary>
/// Proves against PostgreSQL that a retail price edit keeps the physical lot, its stock and its
/// receipt payable, and that a receipt cost correction posts only its difference, leaving every
/// sale's cost snapshot and the lot's returns intact.
/// </summary>
/// <remarks>
/// Every assertion about stored rows reads through a fresh context, so it sees what was committed.
/// </remarks>
[Collection("Integration Tests")]
public sealed partial class PurchaseCostLineageTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private readonly ApiWebApplicationFactory _factory = new(fixture);

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task PriceOnlyEdit_PreservesBatchAndPayable()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 1000m);
        var saleId = await SellAsync(client, shop.OwnerToken, receipt, 4m);
        var soldCost = await SoldCostAsync(saleId);

        var response = await UpdatePricesAsync(
            client,
            shop.OwnerToken,
            receipt.BatchId,
            (await BatchAsync(client, shop.OwnerToken, receipt.BatchId)).Version,
            salesPrice: 130m);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var batch = await db.InventoryBatches.SingleAsync(b => b.ShopId == shop.ShopId);
        Assert.Equal(receipt.BatchId, batch.Id);
        Assert.False(batch.IsVoided);
        Assert.Equal(6m, batch.Quantity);
        Assert.Equal(130m, batch.SalesPrice);
        Assert.Equal(100m, batch.CostPrice);
        Assert.Equal(soldCost, await SoldCostAsync(saleId));

        var revision = await db.BatchPriceRevisions.SingleAsync(r => r.InventoryBatchId == receipt.BatchId);
        Assert.Equal(140m, revision.PreviousSalesPrice);
        Assert.Equal(130m, revision.NewSalesPrice);
        Assert.Equal(shop.OwnerId, revision.PerformedBy);
        await AssertPayableAsync(receipt.BatchId, 1000m);
    }

    [Fact]
    public async Task ReturnAfterPriceEdit_RestocksOriginalLot()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 1000m);
        var saleId = await SellAsync(client, shop.OwnerToken, receipt, 4m);
        var edit = await UpdatePricesAsync(
            client,
            shop.OwnerToken,
            receipt.BatchId,
            (await BatchAsync(client, shop.OwnerToken, receipt.BatchId)).Version,
            salesPrice: 120m);
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);

        var returnResponse = await ReturnAsync(client, shop.OwnerToken, saleId, 1m);

        Assert.Equal(HttpStatusCode.OK, returnResponse.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var active = await db.InventoryBatches.Where(b => b.ShopId == shop.ShopId && !b.IsVoided).ToListAsync();
        var batch = Assert.Single(active);
        Assert.Equal(receipt.BatchId, batch.Id);
        Assert.Equal(7m, batch.Quantity);
        await AssertPayableAsync(receipt.BatchId, 1000m);
    }

    [Fact]
    public async Task TwoPriceEditsAgainstVersion_OneConflicts()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 1000m);
        var shownVersion = (await BatchAsync(client, shop.OwnerToken, receipt.BatchId)).Version;

        var first = await UpdatePricesAsync(client, shop.OwnerToken, receipt.BatchId, shownVersion, salesPrice: 130m);
        var second = await UpdatePricesAsync(client, shop.OwnerToken, receipt.BatchId, shownVersion, salesPrice: 135m);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("Inventory.BatchVersionConflict", await TitleAsync(second));
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(130m, (await db.InventoryBatches.SingleAsync(b => b.Id == receipt.BatchId)).SalesPrice);
        Assert.Equal(1, await db.InventoryBatches.CountAsync(b => b.ShopId == shop.ShopId));
        Assert.Equal(1, await db.BatchPriceRevisions.CountAsync(r => r.InventoryBatchId == receipt.BatchId));
        await AssertPayableAsync(receipt.BatchId, 1000m);
    }

    [Fact]
    public async Task UnchangedPricesAgainstStaleVersion_StillConflicts()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 1000m);
        var shownVersion = (await BatchAsync(client, shop.OwnerToken, receipt.BatchId)).Version;
        await SellAsync(client, shop.OwnerToken, receipt, 1m);

        var response = await UpdatePricesAsync(client, shop.OwnerToken, receipt.BatchId, shownVersion, salesPrice: 140m);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task PartlySoldReceiptCostCorrection_PostsOnlyHundredDelta()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 1000m);
        var saleId = await SellAsync(client, shop.OwnerToken, receipt, 4m);
        var soldCost = await SoldCostAsync(saleId);
        var batch = await BatchAsync(client, shop.OwnerToken, receipt.BatchId);
        Assert.Equal(1000m, batch.ReceiptTotalCost);

        var response = await CorrectCostAsync(
            client,
            shop.OwnerToken,
            batch.ReceiptValueId!.Value,
            batch.ReceiptVersion!.Value,
            1100m,
            "Supplier invoice was ₹1100");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1000m, body.GetProperty("priorTotalCost").GetDecimal());
        Assert.Equal(1100m, body.GetProperty("revisedTotalCost").GetDecimal());
        Assert.Equal(100m, body.GetProperty("delta").GetDecimal());

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var stored = await db.InventoryBatches.SingleAsync(b => b.Id == receipt.BatchId);
        Assert.False(stored.IsVoided);
        Assert.Equal(6m, stored.Quantity);
        Assert.Equal(100m, stored.CostPrice);
        Assert.Equal(soldCost, await SoldCostAsync(saleId));

        var adjustment = await db.PurchaseReceiptCostAdjustments.SingleAsync(a => a.InventoryBatchId == receipt.BatchId);
        Assert.Equal(100m, adjustment.Delta);
        Assert.Equal("Supplier invoice was ₹1100", adjustment.Reason);
        Assert.Equal(shop.OwnerId, adjustment.PerformedBy);
        var ledger = await db.SupplierLedgerEntries.SingleAsync(e => e.Id == adjustment.SupplierLedgerEntryId);
        Assert.Equal(SupplierLedgerEntryType.CostAdjusted, ledger.EntryType);
        Assert.Equal(100m, ledger.Amount);
        Assert.Equal(receipt.SupplierId, ledger.SupplierId);

        var value = await db.PurchaseReceiptValues.SingleAsync(r => r.InventoryBatchId == receipt.BatchId);
        Assert.Equal(1000m, value.OriginalTotalCost);
        Assert.Equal(1100m, value.EffectiveTotalCost);
        await AssertPayableAsync(receipt.BatchId, 1100m);
    }

    [Fact]
    public async Task SuccessivePriceThenCostEdits_NoDuplicateLiability()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 1000m);
        await SellAsync(client, shop.OwnerToken, receipt, 4m);

        Assert.Equal(
            HttpStatusCode.OK,
            (await UpdatePricesAsync(
                client,
                shop.OwnerToken,
                receipt.BatchId,
                (await BatchAsync(client, shop.OwnerToken, receipt.BatchId)).Version,
                salesPrice: 130m)).StatusCode);
        var batch = await BatchAsync(client, shop.OwnerToken, receipt.BatchId);
        Assert.Equal(
            HttpStatusCode.OK,
            (await CorrectCostAsync(
                client,
                shop.OwnerToken,
                batch.ReceiptValueId!.Value,
                batch.ReceiptVersion!.Value,
                1100m,
                "Invoice")).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await UpdatePricesAsync(
                client,
                shop.OwnerToken,
                receipt.BatchId,
                (await BatchAsync(client, shop.OwnerToken, receipt.BatchId)).Version,
                salesPrice: 125m)).StatusCode);
        batch = await BatchAsync(client, shop.OwnerToken, receipt.BatchId);
        Assert.Equal(
            HttpStatusCode.OK,
            (await CorrectCostAsync(
                client,
                shop.OwnerToken,
                batch.ReceiptValueId!.Value,
                batch.ReceiptVersion!.Value,
                1050m,
                "Credit for damaged cartons")).StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var entries = await db.SupplierLedgerEntries.Where(e => e.BatchId == receipt.BatchId).OrderBy(e => e.CreatedAt).ToListAsync();
        Assert.Equal([1000m, 100m, -50m], entries.Select(e => e.Amount));
        Assert.Equal(1, entries.Count(e => e.EntryType == SupplierLedgerEntryType.GoodsReceived));
        Assert.Equal(1, await db.InventoryBatches.CountAsync(b => b.ShopId == shop.ShopId));
        Assert.Equal(6m, (await db.InventoryBatches.SingleAsync(b => b.Id == receipt.BatchId)).Quantity);
        await AssertPayableAsync(receipt.BatchId, 1050m);
    }

    [Fact]
    public async Task CostCorrection_KeyedResend_ReplaysWithoutSecondDelta()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 1000m);
        var batch = await BatchAsync(client, shop.OwnerToken, receipt.BatchId);
        var key = $"receipt-cost-{Guid.NewGuid():N}";

        var first = await CorrectCostAsync(
            client,
            shop.OwnerToken,
            batch.ReceiptValueId!.Value,
            batch.ReceiptVersion!.Value,
            1100m,
            "Invoice",
            key);
        var resend = await CorrectCostAsync(
            client,
            shop.OwnerToken,
            batch.ReceiptValueId!.Value,
            batch.ReceiptVersion!.Value,
            1100m,
            "Invoice",
            key);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, resend.StatusCode);
        var firstId = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("adjustmentId").GetGuid();
        var resendId = (await resend.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("adjustmentId").GetGuid();
        Assert.Equal(firstId, resendId);
        await AssertPayableAsync(receipt.BatchId, 1100m);
    }

    [Fact]
    public async Task CostCorrection_StaleReceiptVersion_Conflicts()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 1000m);
        var batch = await BatchAsync(client, shop.OwnerToken, receipt.BatchId);

        var first = await CorrectCostAsync(
            client,
            shop.OwnerToken,
            batch.ReceiptValueId!.Value,
            batch.ReceiptVersion!.Value,
            1100m,
            "Invoice");
        var stale = await CorrectCostAsync(
            client,
            shop.OwnerToken,
            batch.ReceiptValueId!.Value,
            batch.ReceiptVersion!.Value,
            1200m,
            "Second invoice");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("PurchaseReceipt.VersionConflict", await TitleAsync(stale));
        await AssertPayableAsync(receipt.BatchId, 1100m);
    }

    [Fact]
    public async Task CostCorrection_ByManager_IsForbidden()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 1000m);
        var batch = await BatchAsync(client, shop.OwnerToken, receipt.BatchId);
        var managerToken = await AddMemberAndLoginAsync(client, shop.OwnerToken, shop.ShopId, "Manager");

        var response = await CorrectCostAsync(
            client,
            managerToken,
            batch.ReceiptValueId!.Value,
            batch.ReceiptVersion!.Value,
            1100m,
            "Invoice");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertPayableAsync(receipt.BatchId, 1000m);
    }

    [Fact]
    public async Task VoidAfterCostCorrection_NetsPayableToZero()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 1000m);
        var batch = await BatchAsync(client, shop.OwnerToken, receipt.BatchId);
        Assert.Equal(
            HttpStatusCode.OK,
            (await CorrectCostAsync(
                client,
                shop.OwnerToken,
                batch.ReceiptValueId!.Value,
                batch.ReceiptVersion!.Value,
                1100m,
                "Invoice")).StatusCode);

        using var voidRequest = Authorized(HttpMethod.Post, $"/api/inventory/batches/{receipt.BatchId}/void", shop.OwnerToken);
        voidRequest.Content = JsonContent.Create(new { });
        var voidResponse = await client.SendAsync(voidRequest);

        Assert.Equal(HttpStatusCode.OK, voidResponse.StatusCode);
        await AssertPayableAsync(receipt.BatchId, 0m);
    }

    [Fact]
    public async Task VoidOfRoundedReceipt_ReversesThePostedTotal()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);

        // 3 for ₹100.00: the unit cost rounds to ₹33.33, but ₹100.00 was posted.
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 3m, 100m);

        using var voidRequest = Authorized(HttpMethod.Post, $"/api/inventory/batches/{receipt.BatchId}/void", shop.OwnerToken);
        voidRequest.Content = JsonContent.Create(new { });
        var voidResponse = await client.SendAsync(voidRequest);

        Assert.Equal(HttpStatusCode.OK, voidResponse.StatusCode);
        await AssertPayableAsync(receipt.BatchId, 0m);
    }

    [Fact]
    public async Task PriceEdit_WithoutExpectedVersion_IsMalformedNotConflict()
    {
        using var client = CreateClient();
        var shop = await CreateShopAsync(client);
        var receipt = await ReceiveAsync(client, shop.OwnerToken, 10m, 1000m);

        using var request = Authorized(HttpMethod.Put, $"/api/inventory/batches/{receipt.BatchId}/prices", shop.OwnerToken);
        request.Content = JsonContent.Create(new { mrp = 150m, salesPrice = 130m, taxRatePercent = 0m, taxIncluded = false });
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Inventory.PriceVersionRequired", await TitleAsync(response));
    }
}
