using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;
using ClosedXML.Excel;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed partial class ExpiryDispositionTests(PostgreSqlTestFixture fixture) : ExpiryDispositionFixture(fixture)
{
    [Fact]
    public async Task ExpiredCustomerReturn_IsQuarantinedNotSellable()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        await RecordReturnAsync(shop, sale, ReturnPayoutDestination.Refund, Line(sale.LineId, quantity: 2m));
        var stock = await QueryAsync(db => db.InventoryBatches.SingleAsync(x => x.Id == sale.BatchId));
        Assert.Equal(7m, stock.Quantity);
        Assert.Equal(2m, stock.QuarantinedQuantity);
        Assert.Equal(5m, stock.UnquarantinedQuantity);
        Assert.Equal(0, await QueryAsync(db => db.InventoryAdjustments.CountAsync(x => x.InventoryBatchId == sale.BatchId)));
    }

    [Fact]
    public async Task ReturnVoid_ReversesOriginalQuarantine()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var id = await RecordReturnAsync(shop, sale, ReturnPayoutDestination.Refund, Line(sale.LineId, quantity: 2m));
        using var response = await SendAsync(shop, HttpMethod.Post, $"/api/sales/returns/{id}/void", new { reason = "Wrong return" });
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        var batch = await QueryAsync(db => db.InventoryBatches.SingleAsync(x => x.Id == sale.BatchId));
        Assert.Equal(5m, batch.Quantity);
        Assert.Equal(0m, batch.QuarantinedQuantity);
    }
    [Fact]
    public async Task Disposal_RecordsExactlyOneIndependentLoss_AndDurablyReplays()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var held = await RecoverAsync(shop, sale);
        var key = Guid.NewGuid().ToString();
        using var posted = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version, key: key);
        var body = await posted.Content.ReadAsStringAsync();
        Assert.True(posted.IsSuccessStatusCode, body);
        using (var policy = await SendAsync(
            shop,
            HttpMethod.Put,
            "/api/expiry-policies",
            new
            {
                expectedCatalogVersion = 1,
                policy = new { mode = 2, expiryRequired = false, sellThroughExpiryDate = true, warningDays = 7, overrideAllowed = false },
                reason = "Block expired selling after disposal"
            }))
        {
            Assert.True(policy.IsSuccessStatusCode, await policy.Content.ReadAsStringAsync());
        }

        using var replay = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version, key: key);
        Assert.Equal(body, await replay.Content.ReadAsStringAsync());
        var batch = await BatchAsync(sale);
        Assert.Equal((5m, 0m), (batch.Quantity, batch.QuarantinedQuantity));
        var loss = Assert.Single(
            await QueryAsync(db => db.InventoryAdjustments.Where(x => x.InventoryBatchId == sale.BatchId).ToListAsync()));
        Assert.Equal((2m, 80m, 160m), (loss.Quantity, loss.UnitCost, loss.CostImpact));
        Assert.NotNull(loss.DispositionChangeId);
        using var changed = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version, 1m, key);
        await AssertCodeAsync(changed, "Operation.PayloadMismatch");
        using var voidLoss = await SendAsync(
            shop,
            HttpMethod.Post,
            $"/api/inventory/adjustments/{loss.Id}/void",
            new { reason = "Undo disposal" });
        await AssertCodeAsync(voidLoss, "Expiry.DisposalCannotBeVoided");
        using var lookup = await SendAsync(shop, HttpMethod.Get, $"/api/financial-operations/batch-disposition/{key}");
        Assert.True(lookup.IsSuccessStatusCode, await lookup.Content.ReadAsStringAsync());
        Assert.Equal(2, await QueryAsync(db => db.BatchDispositionChanges.CountAsync(x => x.InventoryBatchId == sale.BatchId)));
    }

    [Fact]
    public async Task OriginallyExpiredRoot_CannotReleaseEvenAfterAuditedDateExtension()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var held = await RecoverAsync(shop, sale);
        await CorrectDateAsync(shop, held.Batch);
        var batch = await BatchAsync(sale);
        using (var availability = await SendAsync(shop, HttpMethod.Get, $"/api/inventory/batches/available?barcode={batch.Item.Barcode}"))
        {
            var lot = (await availability.Content.ReadFromJsonAsync<JsonElement>())[0];
            Assert.Equal(7m, lot.GetProperty("quantity").GetDecimal());
            Assert.Equal(2m, lot.GetProperty("quarantinedQuantity").GetDecimal());
            Assert.Equal(5m, lot.GetProperty("availableQuantity").GetDecimal());
        }
        using var response = await DisposeAsync(shop, batch.Id, held.Root, batch.Version, action: "Release");
        await AssertCodeAsync(response, "Expiry.OriginallyExpired");
        Assert.Equal((7m, 2m), ((await BatchAsync(sale)).Quantity, (await BatchAsync(sale)).QuarantinedQuantity));
    }

    [Fact]
    public async Task MissingDateRoot_ReleaseRequiresAuditedCorrection_AndPreservesPhysicalStock()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m, missingDate: true);
        using (var policy = await SendAsync(
            shop,
            HttpMethod.Put,
            "/api/expiry-policies",
            new
            {
                expectedCatalogVersion = 1,
                policy = new { mode = 0, expiryRequired = true, sellThroughExpiryDate = true, warningDays = 7, overrideAllowed = false },
                reason = "Require source dates"
            }))
        {
            Assert.True(policy.IsSuccessStatusCode, await policy.Content.ReadAsStringAsync());
        }

        var held = await RecoverAsync(shop, sale);
        using (var refused = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version, action: "Release"))
        {
            await AssertCodeAsync(refused, "Expiry.ReleaseIneligible");
        }

        await CorrectDateAsync(shop, held.Batch);
        var batch = await BatchAsync(sale);
        using var released = await DisposeAsync(shop, batch.Id, held.Root, batch.Version, action: "Release");
        Assert.True(released.IsSuccessStatusCode, await released.Content.ReadAsStringAsync());
        batch = await BatchAsync(sale);
        Assert.Equal((7m, 0m), (batch.Quantity, batch.QuarantinedQuantity));
        using var voided = await SendAsync(
            shop,
            HttpMethod.Post,
            $"/api/sales/returns/{held.Return}/void",
            new { reason = "Wrong return" });
        await AssertCodeAsync(voided, "Expiry.SourceDispositionConsumed");
    }

    [Fact]
    public async Task ReturnVoid_UsesOriginalRoot_AfterDateAndPolicyChange()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var held = await RecoverAsync(shop, sale);
        await CorrectDateAsync(shop, held.Batch);
        using var voided = await SendAsync(
            shop,
            HttpMethod.Post,
            $"/api/sales/returns/{held.Return}/void",
            new { reason = "Wrong return" });
        Assert.True(voided.StatusCode == HttpStatusCode.NoContent, await voided.Content.ReadAsStringAsync());
        var batch = await BatchAsync(sale);
        Assert.Equal((5m, 0m), (batch.Quantity, batch.QuarantinedQuantity));
        Assert.Equal(0, await QueryAsync(db => db.InventoryAdjustments.CountAsync(x => x.InventoryBatchId == batch.Id)));
        var changes = await QueryAsync(db => db.BatchDispositionChanges.Where(x => x.InventoryBatchId == batch.Id).ToListAsync());
        var reverse = Assert.Single(changes, x => x.Action == "Reverse");
        Assert.Equal(held.Root, reverse.RootChangeId);
    }

    [Fact]
    public async Task DisposedRoot_CannotVoidOrConsumeAnotherReturnsQuarantine()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var first = await RecoverAsync(shop, sale);
        var second = await RecoverAsync(shop, sale, 1m);
        using (var disposed = await DisposeAsync(shop, sale.BatchId, first.Root, second.Batch.Version, 1m))
        {
            Assert.True(disposed.IsSuccessStatusCode, await disposed.Content.ReadAsStringAsync());
        }

        using (var refused = await SendAsync(
            shop,
            HttpMethod.Post,
            $"/api/sales/returns/{first.Return}/void",
            new { reason = "Wrong return" }))
        {
            await AssertCodeAsync(refused, "Expiry.SourceDispositionConsumed");
        }

        using (var allowed = await SendAsync(
            shop,
            HttpMethod.Post,
            $"/api/sales/returns/{second.Return}/void",
            new { reason = "Wrong return" }))
        {
            Assert.True(allowed.StatusCode == HttpStatusCode.NoContent, await allowed.Content.ReadAsStringAsync());
        }

        var batch = await BatchAsync(sale);
        Assert.Equal((6m, 1m), (batch.Quantity, batch.QuarantinedQuantity));
        var roots = await QueryAsync(db => db.BatchDispositionChanges.Where(x => x.InventoryBatchId == batch.Id).ToListAsync());
        Assert.Equal(batch.QuarantinedQuantity, roots.Sum(x => x.RootChangeId is null ? x.Quantity : -x.Quantity));
    }

    [Fact]
    public async Task OrdinaryCountAndDecrease_CannotConsumeQuarantinedSubset()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var held = await RecoverAsync(shop, sale);
        using (var count = await SendAsync(
            shop,
            HttpMethod.Post,
            $"/api/inventory/batches/{sale.BatchId}/count",
            new { expectedVersion = held.Batch.Version, countedQuantity = 1m, reason = "Physical count" }))
        {
            await AssertCodeAsync(count, "Expiry.QuarantineProtected");
        }

        using (var decrease = await SendAsync(
            shop,
            HttpMethod.Post,
            $"/api/inventory/batches/{sale.BatchId}/adjust",
            new { direction = 2, reason = 6, quantity = 6m, notes = "Ordinary loss" }))
        {
            Assert.False(decrease.IsSuccessStatusCode);
        }

        var batch = await BatchAsync(sale);
        Assert.Equal((7m, 2m), (batch.Quantity, batch.QuarantinedQuantity));
    }

    [Fact]
    public async Task Disposition_ValidatesRootScopeQuantityScaleAndVersion()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var held = await RecoverAsync(shop, sale);
        using (var scale = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version, .5m))
        {
            await AssertCodeAsync(scale, "Expiry.QuantityPrecisionExceeded");
        }

        using (var stale = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version + 1))
        {
            await AssertCodeAsync(stale, "Expiry.BatchVersionConflict");
        }

        using (var root = await DisposeAsync(shop, sale.BatchId, Guid.NewGuid(), held.Batch.Version))
        {
            await AssertCodeAsync(root, "Expiry.RootMismatch");
        }

        using (var excessive = await DisposeAsync(shop, sale.BatchId, held.Root, held.Batch.Version, 3m))
        {
            await AssertCodeAsync(excessive, "Expiry.RootInsufficient");
        }

        using var other = await OpenShopAsync();
        var otherSale = await SellGoodsAsync(other, quantity: 5m);
        var otherBatch = await BatchAsync(otherSale);
        using (var cross = await DisposeAsync(other, otherSale.BatchId, held.Root, otherBatch.Version))
        {
            await AssertCodeAsync(cross, "Expiry.RootMismatch");
        }

        using (var history = await SendAsync(other, HttpMethod.Get, $"/api/inventory/batches/{sale.BatchId}/dispositions"))
        {
            Assert.Equal(HttpStatusCode.NotFound, history.StatusCode);
        }
    }

    [Fact]
    public async Task MissingDateRoot_UnauditedCurrentDateCannotAuthorizeRelease()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m, missingDate: true);
        using (var policy = await SendAsync(
            shop,
            HttpMethod.Put,
            "/api/expiry-policies",
            new
            {
                expectedCatalogVersion = 1,
                policy = new { mode = 0, expiryRequired = true, sellThroughExpiryDate = true, warningDays = 7, overrideAllowed = false },
                reason = "Require source dates"
            }))
        {
            Assert.True(policy.IsSuccessStatusCode, await policy.Content.ReadAsStringAsync());
        }

        var held = await RecoverAsync(shop, sale);
        await QueryAsync(
            db => db.Database.ExecuteSqlAsync($"UPDATE inventory_batches SET expiry_date = {Today.AddDays(30)} WHERE id = {sale.BatchId}"));
        var batch = await BatchAsync(sale);
        using var response = await DisposeAsync(shop, batch.Id, held.Root, batch.Version, action: "Release");
        await AssertCodeAsync(response, "Expiry.ReleaseIneligible");
    }

    [Fact]
    public async Task RestrictedRole_CannotChangeRetainedRootOrSource_AndReadsOnlyOwnShop()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var held = await RecoverAsync(shop, sale);
        using var other = await OpenShopAsync();
        var foreign = await SellGoodsAsync(other, quantity: 5m);
        var foreignHeld = await RecoverAsync(other, foreign);
        await using var db = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(RuntimeConnectionString).UseSnakeCaseNamingConvention().Options);
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlAsync($"SELECT set_config('app.active_shop_id', {held.Batch.ShopId.ToString()}, true)");
            Assert.Equal(0, await db.BatchDispositionChanges.CountAsync(x => x.Id == foreignHeld.Root));
            Assert.Single(await db.BatchDispositionChanges.ToListAsync());
            var exception = await Assert.ThrowsAsync<Npgsql.PostgresException>(
                () => db.Database.ExecuteSqlAsync($"UPDATE batch_disposition_changes SET quantity = 1 WHERE id = {held.Root}"));
            Assert.Equal(Npgsql.PostgresErrorCodes.CheckViolation, exception.SqlState);
        }
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlAsync($"SELECT set_config('app.active_shop_id', {held.Batch.ShopId.ToString()}, true)");
            var exception = await Assert.ThrowsAsync<Npgsql.PostgresException>(
                () => db.Database.ExecuteSqlAsync($"DELETE FROM batch_disposition_changes WHERE id = {held.Root}"));
            Assert.Equal(Npgsql.PostgresErrorCodes.CheckViolation, exception.SqlState);
        }
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlAsync($"SELECT set_config('app.active_shop_id', {held.Batch.ShopId.ToString()}, true)");
            var exception = await Assert.ThrowsAsync<Npgsql.PostgresException>(
                () => db.Database.ExecuteSqlAsync(
                    $"UPDATE sale_return_items SET quarantine_change_id = {foreignHeld.Root} WHERE sale_return_id = {held.Return}"));
            Assert.Equal(Npgsql.PostgresErrorCodes.CheckViolation, exception.SqlState);
        }
    }

    [Fact]
    public async Task UnreconciledQuarantine_RefusesEveryQuarantineWriter()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop, quantity: 5m);
        var held = await RecoverAsync(shop, sale);
        // Only raw SQL can set a quarantined quantity that no open hold explains; the application refuses to build on it.
        await SetQuarantinedQuantityAsync(sale.BatchId, 3m);
        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() =>
            QuarantineReconciliation.AssertReconciledAsync(Factory.MigratorConnectionString));
        var batch = await BatchAsync(sale);

        using (var disposed = await DisposeAsync(shop, batch.Id, held.Root, batch.Version))
        {
            await AssertCodeAsync(disposed, "Expiry.QuarantineUnreconciled");
        }

        using (var voided = await SendAsync(shop, HttpMethod.Post, $"/api/sales/returns/{held.Return}/void",
            new { reason = "Wrong return" }))
        {
            await AssertCodeAsync(voided, "Expiry.QuarantineUnreconciled");
        }

        using (var returned = await SendAsync(shop, HttpMethod.Post, $"/api/sales/{sale.SaleId}/returns",
            new { payoutDestination = (int)ReturnPayoutDestination.Refund, items = new[] { Line(sale.LineId, quantity: 1m) } }))
        {
            await AssertCodeAsync(returned, "Expiry.QuarantineUnreconciled");
        }

        Assert.Equal(1, await QueryAsync(db => db.BatchDispositionChanges.CountAsync(x => x.InventoryBatchId == sale.BatchId)));
        Assert.False((await ReturnAsync(held.Return)).IsVoided);
        var unchanged = await BatchAsync(sale);
        Assert.Equal((7m, 3m), (unchanged.Quantity, unchanged.QuarantinedQuantity));
        await SetQuarantinedQuantityAsync(sale.BatchId, 2m);
    }
}
