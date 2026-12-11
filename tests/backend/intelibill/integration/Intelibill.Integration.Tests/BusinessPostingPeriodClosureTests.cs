using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed partial class BusinessPostingPeriodClosureTests(PostgreSqlTestFixture fixture) : BusinessPostingPeriodTestBase(fixture)
{
    [Fact]
    public async Task CloseAndReopen_OwnerOnly_Audited()
    {
        var shop = await OpenShopAsync();

        // Tokens are issued on the real clock; it only moves once both exist. A role change ends the old token, so the manager signs
        // in to the shop again for a fresh one.
        await SetRoleAsync(shop, "Manager");
        var manager = await SwitchTokenAsync(shop);
        using (var refused = await SendAsync(
            manager,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/close",
            Transition("June books final", "close-1")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using (var managerList = await SendAsync(manager, HttpMethod.Get, "/api/posting-periods?fiscalYear=2026"))
        {
            Assert.Equal(HttpStatusCode.OK, managerList.StatusCode);
        }

        await SetRoleAsync(shop, "Owner");
        shop = await SwitchTokenAsync(shop);
        Clock.Set(Utc(2026, 7, 5, 6, 0));

        using (var closed = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/close",
            Transition("June books final", "close-1")))
        {
            var body = await closed.Content.ReadAsStringAsync();
            Assert.True(closed.StatusCode == HttpStatusCode.OK, body);
            var json = JsonElement.Parse(body);
            Assert.Equal("Closed", json.GetProperty("state").GetString());
            Assert.Equal("2026-06-01", json.GetProperty("startDate").GetString());
            Assert.Equal("2026-06-30", json.GetProperty("endDate").GetString());
        }

        using (var list = await GetJsonAsync(shop, "/api/posting-periods?fiscalYear=2026"))
        {
            var periods = list.RootElement.GetProperty("periods").EnumerateArray().ToList();
            Assert.Equal(2026, list.RootElement.GetProperty("fiscalYearStart").GetInt32());
            Assert.Equal(12, periods.Count);
            Assert.Equal("2026-04-01", periods[0].GetProperty("startDate").GetString());
            Assert.Equal("2027-03-31", periods[11].GetProperty("endDate").GetString());
            var june = periods[2];
            Assert.Equal("2026-06-01", june.GetProperty("startDate").GetString());
            Assert.Equal("Closed", june.GetProperty("state").GetString());
            Assert.Equal(shop.UserId, june.GetProperty("closedByUserId").GetGuid());
            var closeEvent = Assert.Single(june.GetProperty("events").EnumerateArray());
            Assert.Equal("Closed", closeEvent.GetProperty("action").GetString());
            Assert.Equal("June books final", closeEvent.GetProperty("reason").GetString());
            Assert.All(periods.Where((_, i) => i != 2), p => Assert.Equal("Open", p.GetProperty("state").GetString()));
        }

        await VerifyReopeningAsync(shop);
    }

    private async Task VerifyReopeningAsync(Shop shop)
    {
        using (var reopened = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/reopen",
            Transition("Missed invoice", "reopen-1")))
        {
            var body = await reopened.Content.ReadAsStringAsync();
            Assert.True(reopened.StatusCode == HttpStatusCode.OK, body);
            var json = JsonElement.Parse(body);
            Assert.Equal("Open", json.GetProperty("state").GetString());
            Assert.Equal(
                ["Closed", "Reopened"],
                json.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("action").GetString()!).ToArray());
        }

        // The same key and content replays the committed answer without a third event.
        using (var replay = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/reopen",
            Transition("  Missed invoice ", "reopen-1")))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(2, JsonElement.Parse(await replay.Content.ReadAsStringAsync()).GetProperty("events").GetArrayLength());
        }

        using (var mismatch = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/reopen",
            Transition("A different reason", "reopen-1")))
        {
            Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
            Assert.Contains("Operation.PayloadMismatch", await mismatch.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Equal(2, await ScalarAsync<long>(
            "SELECT count(*) FROM posting_period_events WHERE shop_id = @shop", ("shop", shop.ShopId)));
    }

    [Fact]
    public async Task Close_RefusesBadInput()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 7, 5, 6, 0));

        foreach (var period in new[] { "2026-13", "2026-6", "June", "2026-06-01" })
        {
            using var invalid = await SendAsync(
                shop,
                HttpMethod.Post,
                $"/api/posting-periods/{period}/close",
                Transition("reason", "k-" + period));
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        using (var blank = await SendAsync(shop, HttpMethod.Post, "/api/posting-periods/2026-06/close", Transition("   ", "blank")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        }

        using (var longReason = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/close",
            Transition(new string('x', 501), "long")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, longReason.StatusCode);
        }

        using (var noKey = await SendAsync(shop, HttpMethod.Post, "/api/posting-periods/2026-06/close", new { reason = "no key" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        }

        using (var notEnded = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-07/close",
            Transition("too early", "early")))
        {
            Assert.Equal(HttpStatusCode.Conflict, notEnded.StatusCode);
            Assert.Contains("PostingPeriod.NotEnded", await notEnded.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        using (var alreadyOpen = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/reopen",
            Transition("nothing to reopen", "open")))
        {
            Assert.Equal(HttpStatusCode.Conflict, alreadyOpen.StatusCode);
            Assert.Contains("PostingPeriod.AlreadyOpen", await alreadyOpen.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        // Every refusal rolled back, so the failed attempts left neither a receipt nor an event.
        Assert.Equal(0, await ScalarAsync<long>(
            "SELECT count(*) FROM posting_period_events WHERE shop_id = @shop", ("shop", shop.ShopId)));
        Assert.Equal(0, await ScalarAsync<long>(
            "SELECT count(*) FROM operation_receipts WHERE shop_id = @shop", ("shop", shop.ShopId)));
    }

    [Fact]
    public async Task OnlineSale_IntoAClosedMonth_IsRefusedBeforeAnyNumberOrLock()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        Clock.Set(Utc(2026, 6, 15, 6, 0));
        await SellAsync(shop, stock);
        Clock.Set(Utc(2026, 7, 2, 6, 0));
        using (var closed = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/close",
            Transition("books final", "sale-close")))
        {
            Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        }

        Clock.Set(Utc(2026, 6, 20, 6, 0));
        var salesBefore = await ScalarAsync<long>("SELECT count(*) FROM sales WHERE shop_id = @shop", ("shop", shop.ShopId));
        var sequenceBefore = await ScalarAsync<long>(
            "SELECT coalesce(sum(next_number), 0) FROM invoice_sequences WHERE shop_id = @shop",
            ("shop", shop.ShopId));
        using var refused = await SendAsync(shop, HttpMethod.Post, "/api/sales", SaleBody(stock));
        var body = await refused.Content.ReadAsStringAsync();
        Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
        Assert.Contains("PostingPeriod.Closed", body, StringComparison.Ordinal);

        Assert.Equal(salesBefore, await ScalarAsync<long>("SELECT count(*) FROM sales WHERE shop_id = @shop", ("shop", shop.ShopId)));
        Assert.Equal(
            sequenceBefore,
            await ScalarAsync<long>(
                "SELECT coalesce(sum(next_number), 0) FROM invoice_sequences WHERE shop_id = @shop",
                ("shop", shop.ShopId)));
    }

    [Fact]
    public async Task VoidingAJuneAdjustmentInJuly_IsRefused_WhenJuneIsClosed()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        Clock.Set(Utc(2026, 6, 20, 6, 0));
        Guid adjustmentId;
        using (var adjust = await SendAsync(shop, HttpMethod.Post, $"/api/inventory/batches/{stock.BatchId}/adjust",
            new
            {
                direction = (int)InventoryAdjustmentDirection.Decrease,
                reason = (int)InventoryAdjustmentReason.Damaged,
                quantity = 1m,
                performedAt = (DateTimeOffset?)null,
                notes = "June wastage"
            }))
        {
            var body = await adjust.Content.ReadAsStringAsync();
            Assert.True(adjust.StatusCode == HttpStatusCode.OK, body);
            adjustmentId = JsonElement.Parse(body).GetProperty("adjustmentId").GetGuid();
        }

        Clock.Set(Utc(2026, 7, 2, 6, 0));
        using (var closed = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/close",
            Transition("books final", "adj-void-close")))
        {
            Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        }

        var junePnl = await ProfitLossBodyAsync(shop, June1, June30);
        var quantityBefore = await ScalarAsync<decimal>("SELECT quantity FROM inventory_batches WHERE id = @id", ("id", stock.BatchId));

        using (var voided = await SendAsync(
            shop,
            HttpMethod.Post,
            $"/api/inventory/adjustments/{adjustmentId}/void",
            new { reason = "Entered twice" }))
        {
            var body = await voided.Content.ReadAsStringAsync();
            Assert.True(voided.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Contains("PostingPeriod.Closed", body, StringComparison.Ordinal);
        }

        Assert.False(
            await QueryAsync(
                db => db.InventoryAdjustments.AsNoTracking().Where(a => a.Id == adjustmentId).Select(a => a.IsVoided).SingleAsync()));
        Assert.Equal(
            quantityBefore,
            await ScalarAsync<decimal>("SELECT quantity FROM inventory_batches WHERE id = @id", ("id", stock.BatchId)));
        Assert.Equal(junePnl, await ProfitLossBodyAsync(shop, June1, June30));
    }
}
