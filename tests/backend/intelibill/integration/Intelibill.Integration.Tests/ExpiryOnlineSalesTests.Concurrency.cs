using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Expiry;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Services.Expiry;
using Intelibill.Infrastructure.Services.Time;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed partial class ExpiryOnlineSalesTests
#pragma warning restore CA1506
{
    private async Task WaitForFenceWaiter(CancellationToken cancellationToken = default)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var timeout = DateTimeOffset.UtcNow.AddSeconds(4);
        while (DateTimeOffset.UtcNow < timeout)
        {
            var count = await db.Database.SqlQuery<int>(
                $"""
                SELECT count(*)::int AS "Value" FROM pg_stat_activity WHERE datname = current_database() AND
                wait_event_type = 'Lock' AND query LIKE '%shop_expiry_states%'
                """).SingleAsync(
                    cancellationToken);
            if (count > 0)
            {
                return;
            }

            await Task.Delay(20, cancellationToken);
        }
        Assert.Fail("Expected a real PostgreSQL expiry-fence waiter.");
    }
    [Fact]
    public async Task SaleSharedFence_PolicyEditWaitsThenSaleRetainsOriginalDecision()
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var batch = await Receive(client, barcode, new(2020, 1, 1));
        _barrier.Enabled = true;
        var sale = client.PostAsJsonAsync("/api/sales", Sale(batch, barcode));
        await _barrier.Acquired.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var edit = client.PutAsJsonAsync(
            "/api/expiry-policies",
            new
            {
                expectedCatalogVersion = 1,
                policy = new
                {
                    mode = "Block",
                    expiryRequired = false,
                    sellThroughExpiryDate = true,
                    warningDays = 7,
                    overrideAllowed = false
                },
                reason = "change during sale"
            });
        try
        { await WaitForFenceWaiter(); Assert.False(edit.IsCompleted); }
        finally { _barrier.Release.TrySetResult(); }
        using var posted = await sale;
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);
        using var changed = await edit;
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var evidence = (await posted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("expiryDecisions")[0];
        Assert.Equal("Ignore", evidence.GetProperty("policy").GetProperty("mode").GetString());
        Assert.Equal(9m, (await Facts(seed.Shop, batch)).Quantity);
    }
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task PolicyExclusiveFence_WinningEditMakesWaitingSaleSeeBlock()
#pragma warning restore CA1506
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var batch = await Receive(client, barcode, new(2020, 1, 1));
        var before = await Facts(seed.Shop, batch);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        Assert.False((await new ExpiryPolicyFence(db).AcquireAsync(seed.Shop, true, default)).IsError);
        var state = await db.ShopExpiryStates.SingleAsync(x => x.ShopId == seed.Shop);
        var version = state.Advance(true);
        db.ExpiryPolicyRevisions.Add(
            ExpiryPolicyRevision.Create(
                seed.Shop,
                null,
                version,
                new(version, Intelibill.Domain.ValueObjects.ExpiryMode.Block, false, true, 7, false),
                seed.Actor,
                "before sale",
                _time.Now));
        await db.SaveChangesAsync();
        _barrier.Enabled = true;
        var sale = client.PostAsJsonAsync("/api/sales", Sale(batch, barcode));
        await _barrier.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForFenceWaiter();
        Assert.False(_barrier.Acquired.Task.IsCompleted);
        await tx.CommitAsync();
        _barrier.Release.TrySetResult();
        using var refused = await sale;
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("Expiry.Expired", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        Assert.Equal(before, await Facts(seed.Shop, batch));
    }
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task PurchaseOrderReceipt_AnyInvalidDateRollsBackWholeGroup()
#pragma warning restore CA1506
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var original = await Receive(client, barcode, new(2030, 1, 1));
        await Policy(client, "Block", required: true);
        Guid orderId;
        Guid lineId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var batch = await db.InventoryBatches.SingleAsync(x => x.Id == original);
            var supplierId = await db.Suppliers.Where(x => x.ShopId == seed.Shop && x.IsSystem).Select(x => x.Id).SingleAsync();
            var order = PurchaseOrder.CreateDraft(seed.Shop, $"PO-{Guid.NewGuid():N}"[..24], supplierId, null, null, null, null);
            var line = order.AddLine(batch.ItemId, "Expiry product", 2, 1);
            order.Place(supplierId);
            db.PurchaseOrders.Add(order);
            await db.SaveChangesAsync();
            orderId = order.Id;
            lineId = line.Id;
        }
        foreach (var dates in new[] { (Expiry: (DateOnly?)null, Manufacturing: (DateOnly?)null), (Expiry: (DateOnly?)new DateOnly(
            2030,
            1,
            1), Manufacturing: (DateOnly?)new DateOnly(2031, 1, 1)) })
        {
            using var refused = await client.PostAsJsonAsync($"/api/purchase-orders/{orderId}/receipts", new
            {
                operationId = Guid.NewGuid(),
                notes = "two lots",
                lines = new[]
                {
                    new {
                        purchaseOrderLineId = lineId,
                        barcode,
                        batchNumber = "po-good",
                        quantity = 1,
                        totalPurchaseCost = 1,
                        mrp = 2,
                        salesPrice = 2,
                        taxRatePercent = 0,
                        taxIncluded = false,
                        purchaseTaxIncluded = false,
                        expiryDate = (DateOnly?)new DateOnly(
                        2030,
                        1,
                        1), manufacturingDate = (DateOnly?)null, clientLineId = Guid.NewGuid() },
                    new {
                        purchaseOrderLineId = lineId,
                        barcode,
                        batchNumber = "po-bad",
                        quantity = 1,
                        totalPurchaseCost = 1,
                        mrp = 2,
                        salesPrice = 2,
                        taxRatePercent = 0,
                        taxIncluded = false,
                        purchaseTaxIncluded = false,
                        expiryDate = dates.Expiry,
                        manufacturingDate = dates.Manufacturing,
                        clientLineId = Guid.NewGuid() },
                },
            });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains(
                dates.Expiry is null ? "Expiry.RequiredDateMissing" : "Expiry.InvalidDateOrder",
                await refused.Content.ReadAsStringAsync(),
                StringComparison.Ordinal);
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Empty(await db.PurchaseOrderReceipts.Where(x => x.ShopId == seed.Shop).ToListAsync());
            Assert.Single(await db.InventoryBatches.Where(x => x.ShopId == seed.Shop).ToListAsync());
            Assert.Single(await db.PurchaseReceiptValues.Where(x => x.ShopId == seed.Shop).ToListAsync());
            Assert.Single(await db.SupplierLedgerEntries.Where(x => x.ShopId == seed.Shop).ToListAsync());
            Assert.Equal(0, await db.PurchaseOrderLines.Where(x => x.Id == lineId).Select(x => x.ReceivedQuantity).SingleAsync());
        }
    }
    [Fact]
    public async Task HardBlock_WithActiveTillLeavesSessionVersionAndMoneyUnchanged()
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var batch = await Receive(client, barcode, new(2020, 1, 1));
        await Policy(client, "Block");
        var options = _factory.Services
            .GetRequiredService<Microsoft.Extensions.Options.IOptions<Intelibill.Infrastructure.Options.TillSessionOptions>>().Value;
        options.Enabled = true;
        options.AllowedShopIds = [seed.Shop];
        await TillTestContext.OptInAsync(_factory.MigratorConnectionString, seed.Shop);
        using var tillResponse = await client.PostAsJsonAsync(
            "/api/tills",
            new { name = "Expiry test till", operationKey = Guid.NewGuid().ToString() });
        Assert.True(tillResponse.IsSuccessStatusCode, await tillResponse.Content.ReadAsStringAsync());
        var tillId = (await tillResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var opened = await client.PostAsJsonAsync(
            $"/api/tills/{tillId}/sessions",
            new { cashierId = seed.Actor, openingFloat = 100, operationKey = Guid.NewGuid().ToString() });
        Assert.True(opened.IsSuccessStatusCode, await opened.Content.ReadAsStringAsync());
        var session = await opened.Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = session.GetProperty("id").GetGuid();
        var payload = JsonSerializer.SerializeToNode(Sale(batch, barcode))!;
        payload["till"] = JsonSerializer.SerializeToNode(new { sessionId });
        payload[
            "tenderLines"] = JsonSerializer.SerializeToNode(
                new[] { new { method = "Cash", appliedAmount = 2, cashTendered = 2, change = 0 } });
        var before = await Facts(seed.Shop, batch);
        using var refused = await client.PostAsJsonAsync("/api/sales", payload);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("Expiry.Expired", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(before, await Facts(seed.Shop, batch));
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var persisted = await db.TillSessions.SingleAsync(x => x.Id == sessionId);
        Assert.Equal(session.GetProperty("version").GetUInt32(), persisted.Version);
        Assert.Equal(0, persisted.SourceCount);
        Assert.Empty(await db.TillMovements.Where(x => x.ShopId == seed.Shop).ToListAsync());
    }
    [Fact]
    public async Task SaleSharedFence_DateEditWaitsAndThenRequiresFreshBatchVersion()
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var batch = await Receive(client, barcode, new(2030, 1, 1));
        var initial = await client.GetFromJsonAsync<JsonElement>($"/api/inventory/batches/available?barcode={barcode}");
        var version = initial[0].GetProperty("version").GetUInt32();
        object Edit(
            uint v) => new
            {
                expectedVersion = v,
                mrp = 2,
                salesPrice = 2,
                taxRatePercent = 0,
                taxIncluded = false,
                expiryDate = new DateOnly(
                2020,
                1,
                1),
                reason = "correct date after sale"
            };
        _barrier.Enabled = true;
        var sale = client.PostAsJsonAsync("/api/sales", Sale(batch, barcode));
        await _barrier.Acquired.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var edit = client.PutAsJsonAsync($"/api/inventory/batches/{batch}/prices", Edit(version));
        try
        { await WaitForFenceWaiter(); Assert.False(edit.IsCompleted); }
        finally { _barrier.Release.TrySetResult(); }
        using var posted = await sale;
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);
        using var stale = await edit;
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var evidence = (await posted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("expiryDecisions")[0];
        Assert.Equal("2030-01-01", evidence.GetProperty("expiryDate").GetString());
        var current = await client.GetFromJsonAsync<JsonElement>($"/api/inventory/batches/available?barcode={barcode}");
        using var retried = await client.PutAsJsonAsync(
            $"/api/inventory/batches/{batch}/prices",
            Edit(current[0].GetProperty("version").GetUInt32()));
        Assert.True(retried.IsSuccessStatusCode, await retried.Content.ReadAsStringAsync());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Single(await db.BatchExpiryRevisions.Where(x => x.ShopId == seed.Shop).ToListAsync());
    }
    [Fact]
    public async Task InformationalNearExpiry_WarnsWithoutRequiringApproval()
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var batch = await Receive(client, barcode, new(2026, 10, 22));
        await Policy(client, "Block");
        var projected = await client.GetFromJsonAsync<JsonElement>($"/api/sales/sellables?barcode={barcode}");
        Assert.True(projected[0].GetProperty("sellability").GetProperty("warning").GetBoolean());
        Assert.False(projected[0].GetProperty("sellability").GetProperty("requiresApproval").GetBoolean());
        Assert.Equal(10m, projected[0].GetProperty("availableQuantity").GetDecimal());
        using var posted = await client.PostAsJsonAsync("/api/sales", Sale(batch, barcode));
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);
        var evidence = (await posted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("expiryDecisions")[0];
        Assert.Equal("Expiry.ExpiringSoon", evidence.GetProperty("reasonCode").GetString());
        Assert.Equal(JsonValueKind.Null, evidence.GetProperty("approvedBy").ValueKind);
    }
    [Fact]
    public async Task ItemOverride_BlocksInheritedIgnoreThenResetRestoresCompatibility()
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var batch = await Receive(client, barcode, new(2020, 1, 1));
        Guid itemId;
        using (var scope = _factory.Services.CreateScope())
        {
            itemId = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().InventoryBatches.Where(
                x => x.Id == batch).Select(x => x.ItemId).SingleAsync();
        }

        using var changed = await client.PutAsJsonAsync(
            $"/api/expiry-policies/items/{itemId}",
            new
            {
                expectedCatalogVersion = 1,
                policy = new
                {
                    mode = "Block",
                    expiryRequired = false,
                    sellThroughExpiryDate = true,
                    warningDays = 7,
                    overrideAllowed = false
                },
                reason = "item requires blocking"
            });
        Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync());
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>($"/api/sales/sellables?barcode={barcode}")).EnumerateArray());
        using var blocked = await client.PostAsJsonAsync("/api/sales", Sale(batch, barcode));
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        using var reset = await client.PutAsJsonAsync(
            $"/api/expiry-policies/items/{itemId}",
            new { expectedCatalogVersion = 2, policy = (object?)null, reason = "inherit again" });
        Assert.True(reset.IsSuccessStatusCode, await reset.Content.ReadAsStringAsync());
        using var posted = await client.PostAsJsonAsync("/api/sales", Sale(batch, barcode));
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);
        var evidence = (await posted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("expiryDecisions")[0];
        Assert.Equal(3, evidence.GetProperty("catalogVersion").GetInt64());
        Assert.Equal(1, evidence.GetProperty("policy").GetProperty("version").GetInt64());
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpiryReadSnapshot_DateCorrectionCannotMixOldBatchWithNewCatalog(bool administrative)
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var batch = await Receive(client, barcode, new(2030, 1, 1));
        await Policy(client, "Block");
        var initial = await client.GetFromJsonAsync<JsonElement>($"/api/inventory/batches/available?barcode={barcode}");
        var version = initial[0].GetProperty("version").GetUInt32();
        _projectionRead.Enabled = true;
        var read = administrative ? client.GetAsync(
            "/api/inventory/batches") : client.PostAsJsonAsync(
                "/api/sales/preview",
                new { saleDiscount = new { type = "None", value = 0 }, items = new[] { Line(batch, barcode) } });
        await _projectionRead.Read.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var edit = client.PutAsJsonAsync(
            $"/api/inventory/batches/{batch}/prices",
            new
            {
                expectedVersion = version,
                mrp = 2,
                salesPrice = 2,
                taxRatePercent = 0,
                taxIncluded = false,
                expiryDate = new DateOnly(
                2020,
                1,
                1),
                reason = "correct during projection"
            });
        using var waitCancellation = new CancellationTokenSource();
        var waiting = WaitForFenceWaiter(waitCancellation.Token);
        try
        {
            await VerifyPolicyEditWaitsAsync(edit, waiting);
        }
        finally
        {
            waitCancellation.Cancel();
            _projectionRead.Release.TrySetResult();
            try
            { await waiting; }
            catch (OperationCanceledException) { }
        }
        using var projected = await read;
        Assert.True(projected.IsSuccessStatusCode, await projected.Content.ReadAsStringAsync());
        var body = await projected.Content.ReadFromJsonAsync<JsonElement>();
        var decision = administrative ? body[0].GetProperty("sellability") : body.GetProperty("expiryDecisions")[0].GetProperty("decision");
        Assert.Equal(2, decision.GetProperty("catalogVersion").GetInt64());
        Assert.True(decision.GetProperty("allowed").GetBoolean());
        Assert.Equal(
            version,
            (administrative ? body[
                0].GetProperty("version") : body.GetProperty("expiryDecisions")[0].GetProperty("batchVersion")).GetUInt32());
        using var changed = await edit;
        Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync());
        using var reread = administrative ? await client.GetAsync(
            "/api/inventory/batches") : await client.PostAsJsonAsync(
                "/api/sales/preview",
                new { saleDiscount = new { type = "None", value = 0 }, items = new[] { Line(batch, barcode) } });
        var current = await reread.Content.ReadFromJsonAsync<JsonElement>();
        var currentDecision = administrative ? current[
            0].GetProperty("sellability") : current.GetProperty("expiryDecisions")[0].GetProperty("decision");
        Assert.Equal(3, currentDecision.GetProperty("catalogVersion").GetInt64());
        Assert.False(currentDecision.GetProperty("allowed").GetBoolean());
        if (administrative)
        {
            Assert.Equal("2020-01-01", current[0].GetProperty("expiryDate").GetString());
        }
    }

    private static async Task VerifyPolicyEditWaitsAsync(Task<HttpResponseMessage> edit, Task waiting)
    {
        // Before the fix, the edit commits while the SELECT is paused. Afterwards it waits
        // behind the read's shared fence. Both schedules must return a complete old snapshot.
        await Task.WhenAny(edit, waiting).WaitAsync(TimeSpan.FromSeconds(5));
        if (waiting.IsCompleted)
        {
            await waiting;
        }
        else
        {
            using var prematurelyCommitted = await edit;
            Assert.True(prematurelyCommitted.IsSuccessStatusCode, await prematurelyCommitted.Content.ReadAsStringAsync());
        }
    }
}
