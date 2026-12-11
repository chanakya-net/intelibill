using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
/// <summary>
/// Returns, return voids and credit-note actions compete for one sale's entitlement. Each test runs
/// two real requests against real PostgreSQL, each with its own DbContext, and holds the first one
/// on its way into save — every read and decision made, nothing written — until the competitor has
/// either finished or is seen queued behind a lock. The interleaving under test is therefore the
/// one that actually happens, not whichever the scheduler picked.
/// </summary>
[Collection("Integration Tests")]
public sealed partial class SaleReturnConcurrencyTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
#pragma warning restore CA1506
{
    private readonly ApiWebApplicationFactory _factory = new(fixture, services =>
    {
        services.AddSingleton<SaveBarrier>();
        services.AddScoped<UnitOfWork>();
        services.AddScoped<IUnitOfWork>(sp => new BarrierUnitOfWork(
            sp.GetRequiredService<UnitOfWork>(),
            sp.GetRequiredService<ApplicationDbContext>(),
            sp.GetRequiredService<SaveBarrier>()));
    },
        // The one test whose request is meant to give up on a held lock waits production's budget, not the raised one.
        productionLockBudgets: RunningTest.Is(nameof(LockTimeout_ReturnsRetryableConflictWithNoEffects)));

    public ValueTask InitializeAsync() => _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private SaveBarrier Barrier => _factory.Services.GetRequiredService<SaveBarrier>();

    // ── Entitlement ─────────────────────────────────────────────────────────────

    /// <summary>A service line moves no stock, so no versioned row stands between two returns of it.</summary>
    [Fact]
    public async Task TwoServiceReturns_OnlyOneEntitlementConsumed()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellServiceAsync(shop);

        var (winner, loser) = await RaceAsync(
            HoldWhen.ReturnRecorded,
            () => RecordReturnAsync(shop, sale.SaleId, ServiceLine(sale.ServiceLineId)),
            () => RecordReturnAsync(shop, sale.SaleId, ServiceLine(sale.ServiceLineId)));

        Assert.Equal(HttpStatusCode.OK, winner.StatusCode);
        await AssertRefusedAsync(loser, HttpStatusCode.BadRequest, "SaleReturn.QuantityExceedsRemaining");
        Assert.Equal(1m, await ActiveReturnedQuantityAsync(sale.ServiceLineId));
        Assert.Equal(118m, await ActiveRefundTotalAsync(sale.SaleId));
    }

    /// <summary>A wasted goods line moves no stock either.</summary>
    [Fact]
    public async Task TwoWastageReturns_OnlyOneEntitlementConsumed()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop);

        var (winner, loser) = await RaceAsync(
            HoldWhen.ReturnRecorded,
            () => RecordReturnAsync(shop, sale.SaleId, GoodsLine(sale.GoodsLineId, SaleReturnCondition.Wastage)),
            () => RecordReturnAsync(shop, sale.SaleId, GoodsLine(sale.GoodsLineId, SaleReturnCondition.Wastage)));

        Assert.Equal(HttpStatusCode.OK, winner.StatusCode);
        await AssertRefusedAsync(loser, HttpStatusCode.BadRequest, "SaleReturn.QuantityExceedsRemaining");
        Assert.Equal(1m, await ActiveReturnedQuantityAsync(sale.GoodsLineId));
        Assert.Equal(118m, await ActiveRefundTotalAsync(sale.SaleId));
        Assert.Equal(sale.StockAfterSale, await BatchQuantityAsync(sale.BatchId));
    }

    /// <summary>
    /// The batch row version alone would refuse the second write, but as a generic conflict that
    /// says nothing about entitlement. Under the sale lock the loser re-reads and is told why.
    /// </summary>
    [Fact]
    public async Task TwoRestockableReturns_StockAddedOnce()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop);

        var (winner, loser) = await RaceAsync(
            HoldWhen.ReturnRecorded,
            () => RecordReturnAsync(shop, sale.SaleId, GoodsLine(sale.GoodsLineId, SaleReturnCondition.Restockable)),
            () => RecordReturnAsync(shop, sale.SaleId, GoodsLine(sale.GoodsLineId, SaleReturnCondition.Restockable)));

        Assert.Equal(HttpStatusCode.OK, winner.StatusCode);
        await AssertRefusedAsync(loser, HttpStatusCode.BadRequest, "SaleReturn.QuantityExceedsRemaining");
        Assert.Equal(1m, await ActiveReturnedQuantityAsync(sale.GoodsLineId));
        Assert.Equal(sale.StockAfterSale + 1m, await BatchQuantityAsync(sale.BatchId));
        Assert.Equal(sale.StockAfterSale + 1m, await InventoryQuantityAsync(sale.ItemId));
        Assert.Equal(1, await ReturnMovementCountAsync(sale.BatchId));
    }

    [Fact]
    public async Task MixedGoodsAndServiceReturns_EachLineBounded()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAndServiceAsync(shop);
        object[] lines =
        [
            GoodsLine(sale.GoodsLineId, SaleReturnCondition.Restockable),
            ServiceLine(sale.ServiceLineId),
        ];

        var (winner, loser) = await RaceAsync(
            HoldWhen.ReturnRecorded,
            () => RecordReturnAsync(shop, sale.SaleId, lines),
            () => RecordReturnAsync(shop, sale.SaleId, lines));

        Assert.Equal(HttpStatusCode.OK, winner.StatusCode);
        await AssertRefusedAsync(loser, HttpStatusCode.BadRequest, "SaleReturn.QuantityExceedsRemaining");
        Assert.Equal(1m, await ActiveReturnedQuantityAsync(sale.GoodsLineId));
        Assert.Equal(1m, await ActiveReturnedQuantityAsync(sale.ServiceLineId));
        Assert.Equal(236m, await ActiveRefundTotalAsync(sale.SaleId));
        Assert.Equal(sale.StockAfterSale + 1m, await BatchQuantityAsync(sale.BatchId));
    }

    /// <summary>
    /// A due reduction is capped by the customer's balance across all of their sales, so returns on
    /// two different sales of one customer must not both spend the same ₹118 of due.
    /// </summary>
    [Fact]
    public async Task ReturnsOnTwoSalesOfOneCustomer_ReduceDueOnce()
    {
        using var shop = await OpenShopAsync();
        var customerId = await AddCustomerAsync(shop);
        var onCredit = await SellAsync(shop, [ServiceSaleLine(await AddServiceAsync(shop))], 118m, customerId);
        var paid = await SellAsync(shop, [ServiceSaleLine(await AddServiceAsync(shop))], 118m, customerId, paidInFull: true);

        var (first, second) = await RaceAsync(
            HoldWhen.ReturnRecorded,
            () => RecordReturnAsync(shop, onCredit.SaleId, ServiceLine(onCredit.ServiceLineId)),
            () => RecordReturnAsync(shop, paid.SaleId, ServiceLine(paid.ServiceLineId)));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var dueReduced = await QueryAsync(db => db.SaleReturns
            .Where(r => r.SaleId == onCredit.SaleId || r.SaleId == paid.SaleId)
            .SumAsync(r => r.DueReductionAmount));
        Assert.Equal(118m, dueReduced);
        Assert.Equal(118m, await QueryAsync(db => db.CustomerLedgerEntries
            .Where(e => e.CustomerId == customerId && e.EntryType == CustomerLedgerEntryType.ReturnCredit)
            .SumAsync(e => e.Amount)));
    }

    /// <summary>A preview is advice. Posting re-reads entitlement under the lock.</summary>
    [Fact]
    public async Task PreviewThenCompetingReturn_PostingRevalidates()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellServiceAsync(shop);

        using (var preview = await SendAsync(shop, HttpMethod.Post, $"/api/sales/{sale.SaleId}/returns/preview", new
        {
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            items = new[] { ServiceLine(sale.ServiceLineId) },
        }))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        }

        using (var competing = await RecordReturnAsync(shop, sale.SaleId, ServiceLine(sale.ServiceLineId)))
        {
            Assert.Equal(HttpStatusCode.OK, competing.StatusCode);
        }

        using var posting = await RecordReturnAsync(shop, sale.SaleId, ServiceLine(sale.ServiceLineId));
        await AssertRefusedAsync(posting, HttpStatusCode.BadRequest, "SaleReturn.QuantityExceedsRemaining");
        Assert.Equal(1m, await ActiveReturnedQuantityAsync(sale.ServiceLineId));
    }

    // ── Voids ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// A due-reducing service return voided twice at once. Exactly one void may post the reversal of
    /// the customer's credit; the other learns the return is already voided.
    /// </summary>
    [Fact]
    public async Task DoubleVoid_CreatesOneCreditReversal()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellServiceOnCreditAsync(shop);
        using (var recorded = await RecordReturnAsync(shop, sale.SaleId, ServiceLine(sale.ServiceLineId)))
        {
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        }

        var returnId = await SingleReturnIdAsync(sale.SaleId);
        Assert.Equal(1, await LedgerCountAsync(sale.SaleId, CustomerLedgerEntryType.ReturnCredit));

        var (winner, loser) = await RaceAsync(
            HoldWhen.ReturnVoided,
            () => VoidReturnAsync(shop, returnId),
            () => VoidReturnAsync(shop, returnId));

        Assert.Equal(HttpStatusCode.NoContent, winner.StatusCode);
        await AssertRefusedAsync(loser, HttpStatusCode.BadRequest, "SaleReturn.AlreadyVoided");
        Assert.Equal(1, await LedgerCountAsync(sale.SaleId, CustomerLedgerEntryType.ReturnCreditReversal));
        Assert.Equal(0m, await ActiveReturnedQuantityAsync(sale.ServiceLineId));
    }

    /// <summary>Restocked goods are pulled back exactly once.</summary>
    [Fact]
    public async Task DoubleVoidOfRestockedReturn_RemovesStockOnce()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop);
        using (var recorded = await RecordReturnAsync(shop, sale.SaleId, GoodsLine(sale.GoodsLineId, SaleReturnCondition.Restockable)))
        {
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        }

        var returnId = await SingleReturnIdAsync(sale.SaleId);

        var (winner, loser) = await RaceAsync(
            HoldWhen.ReturnVoided,
            () => VoidReturnAsync(shop, returnId),
            () => VoidReturnAsync(shop, returnId));

        Assert.Equal(HttpStatusCode.NoContent, winner.StatusCode);
        await AssertRefusedAsync(loser, HttpStatusCode.BadRequest, "SaleReturn.AlreadyVoided");
        Assert.Equal(sale.StockAfterSale, await BatchQuantityAsync(sale.BatchId));
        Assert.Equal(sale.StockAfterSale, await InventoryQuantityAsync(sale.ItemId));
    }

    /// <summary>A void that has decided holds the credit note; a redemption waits and finds it void.</summary>
    [Fact]
    public async Task VoidThenRedeem_RedemptionRefused()
    {
        using var shop = await OpenShopAsync();
        var note = await IssueCreditNoteAsync(shop);

        var (winner, loser) = await RaceAsync(
            HoldWhen.ReturnVoided,
            () => VoidReturnAsync(shop, note.ReturnId),
            () => RedeemAsync(shop, note));

        Assert.Equal(HttpStatusCode.NoContent, winner.StatusCode);
        await AssertRefusedAsync(loser, HttpStatusCode.Conflict, "CreditNote.VoidedCannotRedeem");
        await AssertNoVoidedRedeemedNoteAsync(note.Code);
    }

    /// <summary>A redemption that has decided holds the credit note; a void waits and finds it spent.</summary>
    [Fact]
    public async Task RedeemThenVoid_VoidRefused()
    {
        using var shop = await OpenShopAsync();
        var note = await IssueCreditNoteAsync(shop);

        var (winner, loser) = await RaceAsync(
            HoldWhen.CreditNoteRedeemed,
            () => RedeemAsync(shop, note),
            () => VoidReturnAsync(shop, note.ReturnId));

        Assert.Equal(HttpStatusCode.Created, winner.StatusCode);
        await AssertRefusedAsync(loser, HttpStatusCode.Conflict, "SaleReturn.CreditNoteHasRedemptions");
        await AssertNoVoidedRedeemedNoteAsync(note.Code);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.SaleReturns.Where(r => r.Id == note.ReturnId).Select(r => r.IsVoided).SingleAsync());
    }

    /// <summary>Voiding the credit note directly races the same redemption.</summary>
    [Fact]
    public async Task RedeemThenVoidCreditNote_VoidRefused()
    {
        using var shop = await OpenShopAsync();
        var note = await IssueCreditNoteAsync(shop);

        var (winner, loser) = await RaceAsync(
            HoldWhen.CreditNoteRedeemed,
            () => RedeemAsync(shop, note),
            () => SendAsync(shop, HttpMethod.Post, $"/api/credit-notes/{note.Code}/void", new { reason = "Issued in error" }));

        Assert.Equal(HttpStatusCode.Created, winner.StatusCode);
        await AssertRefusedAsync(loser, HttpStatusCode.Conflict, "CreditNote.CannotVoidAfterRedemption");
        await AssertNoVoidedRedeemedNoteAsync(note.Code);
    }

    // ── Lock contract ───────────────────────────────────────────────────────────

    /// <summary>
    /// A sale held longer than the lock budget answers a retryable conflict, and the abandoned
    /// attempt leaves nothing behind.
    /// </summary>
    [Fact]
    public async Task LockTimeout_ReturnsRetryableConflictWithNoEffects()
    {
        using var shop = await OpenShopAsync();
        var sale = await SellGoodsAsync(shop);

        await using (await HoldSaleRowAsync(sale.SaleId))
        {
            using var response = await RecordReturnAsync(shop, sale.SaleId, GoodsLine(sale.GoodsLineId, SaleReturnCondition.Restockable));
            await AssertRefusedAsync(response, HttpStatusCode.Conflict, "SaleReturn.SaleBusy");
        }

        Assert.Equal(0m, await ActiveReturnedQuantityAsync(sale.GoodsLineId));
        Assert.Equal(sale.StockAfterSale, await BatchQuantityAsync(sale.BatchId));
        Assert.Equal(0, await ReturnMovementCountAsync(sale.BatchId));
    }

    /// <summary>
    /// The lock is scoped to the caller's shop: another shop's sale is not found, and is answered at
    /// once rather than after queueing behind whoever holds it.
    /// </summary>
    [Fact]
    public async Task OtherShopsSale_NotFoundWithoutWaitingOnItsLock()
    {
        using var owner = await OpenShopAsync();
        using var outsider = await OpenShopAsync();
        var sale = await SellServiceAsync(owner);
        using (var recorded = await RecordReturnAsync(owner, sale.SaleId, ServiceLine(sale.ServiceLineId)))
        {
            Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        }

        var returnId = await SingleReturnIdAsync(sale.SaleId);

        await using (await HoldSaleRowAsync(sale.SaleId))
        {
            var elapsed = Stopwatch.StartNew();
            using var record = await RecordReturnAsync(outsider, sale.SaleId, ServiceLine(sale.ServiceLineId));
            using var voided = await VoidReturnAsync(outsider, returnId);
            elapsed.Stop();

            Assert.Equal(HttpStatusCode.NotFound, record.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, voided.StatusCode);
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(3), $"Cross-shop requests waited {elapsed.Elapsed}.");
        }

        Assert.Equal(1m, await ActiveReturnedQuantityAsync(sale.ServiceLineId));
    }

    // ── Race harness ────────────────────────────────────────────────────────────

    /// <summary>
    /// Starts <paramref name="first"/> and holds it at save once it has made every decision; starts
    /// <paramref name="second"/>; releases the first once the second has either finished or queued
    /// behind a lock. Returns the first response and the second.
    /// </summary>
    private async Task<(HttpResponseMessage First, HttpResponseMessage Second)> RaceAsync(
        Func<ChangeTracker, bool> holdWhen,
        Func<Task<HttpResponseMessage>> first,
        Func<Task<HttpResponseMessage>> second)
    {
        var pause = Barrier.Hold(holdWhen);
        var firstTask = Task.Run(first);
        await Task.WhenAny(pause.Reached.Task, firstTask).Unwrap().WaitAsync(TimeSpan.FromSeconds(20));
        if (!pause.Reached.Task.IsCompleted)
        {
            var early = await firstTask;
            Assert.Fail($"The first request finished without reaching save: {early.StatusCode} {await early.Content.ReadAsStringAsync()}");
        }

        var secondTask = Task.Run(second);
        await WaitForFinishOrLockWaitAsync(secondTask);
        pause.Release();

        var responses = await Task.WhenAll(firstTask, secondTask).WaitAsync(TimeSpan.FromSeconds(30));
        return (responses[0], responses[1]);
    }

    private async Task WaitForFinishOrLockWaitAsync(Task competitor)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            if (competitor.IsCompleted)
            {
                return;
            }

            // A backend blocked by another's row lock — the competitor queued behind the held
            // request — rather than anything merely waiting on some lock.
            var waiting = await db.Database
                .SqlQueryRaw<int>(
                    "SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() " +
                    "AND pid <> pg_backend_pid() AND backend_type = 'client backend' AND " +
                    "cardinality(pg_blocking_pids(pid)) > 0")
                .SingleAsync();
            if (waiting > 0)
            {
                return;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("The competing request neither finished nor queued behind a lock.");
    }

    /// <summary>Holds the sale row from outside the app, as a stalled transaction would.</summary>
    private async Task<IAsyncDisposable> HoldSaleRowAsync(Guid saleId)
    {
        var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var transaction = await db.Database.BeginTransactionAsync();
        var locked = await db.Database
            .SqlQuery<Guid>($"SELECT id AS \"Value\" FROM sales WHERE id = {saleId} FOR UPDATE")
            .ToListAsync();
        Assert.Single(locked);
        return new HeldRow(scope, transaction);
    }

    private sealed class HeldRow(AsyncServiceScope scope, IAsyncDisposable transaction) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await transaction.DisposeAsync();
            await scope.DisposeAsync();
        }
    }

    private static class HoldWhen
    {
        public static readonly Func<ChangeTracker, bool> ReturnRecorded =
            tracker => tracker.Entries<SaleReturn>().Any(e => e.State == EntityState.Added);

        public static readonly Func<ChangeTracker, bool> ReturnVoided =
            tracker => tracker.Entries<SaleReturn>().Any(e => e.State == EntityState.Modified && e.Entity.IsVoided);

        public static readonly Func<ChangeTracker, bool> CreditNoteRedeemed =
            tracker => tracker.Entries<CreditNoteRedemption>().Any(e => e.State == EntityState.Added);
    }
}
