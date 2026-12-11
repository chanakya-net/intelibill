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
public sealed class BusinessPostingPeriodClosureTests(PostgreSqlTestFixture fixture) : BusinessPostingPeriodTestBase(fixture)
{
    [Fact]
    public async Task CloseAndReopen_OwnerOnly_Audited()
    {
        var shop = await OpenShopAsync();

        // Tokens are issued on the real clock; it only moves once both exist. A role change ends the old token, so the manager signs in to the shop again for a fresh one.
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

    [Fact]
    public async Task ClosedPeriod_BlocksBackdatedPost_AllowsLinkedCurrentCorrection()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        var customerId = await AddCustomerAsync(shop);
        Clock.Set(Utc(2026, 6, 15, 6, 0));
        var invoice = await SellAsync(shop, stock, customerId, paid: 18m);
        Clock.Set(Utc(2026, 7, 2, 6, 0));
        using (var closed = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/close",
            Transition("books final", "linked-close")))
        {
            Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        }

        var juneSales = await JuneSalesDatasetAsync(shop);
        var junePnl = await ProfitLossBodyAsync(shop, June1, June30);
        var expensesBefore = await ScalarAsync<long>("SELECT count(*) FROM expenses WHERE shop_id = @shop", ("shop", shop.ShopId));
        var receiptsBefore = await ScalarAsync<long>("SELECT count(*) FROM payment_receipts WHERE shop_id = @shop", ("shop", shop.ShopId));

        // A backdated expense and a backdated customer payment are refused, with nothing written.
        using (var expense = await SendAsync(shop, HttpMethod.Post, "/api/expenses",
            new { categoryName = "Rent", amount = 500m, paidTo = "Landlord", description = (string?)null, expenseDate = "2026-06-20" }))
        {
            var body = await expense.Content.ReadAsStringAsync();
            Assert.True(expense.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Contains("PostingPeriod.Closed", body, StringComparison.Ordinal);
        }

        using (var payment = await SendAsync(shop, HttpMethod.Post, $"/api/customers/{customerId}/payments",
            new { amount = 50m, paymentDate = "2026-06-25", notes = (string?)null, operationKey = "june-backdated" }))
        {
            var body = await payment.Content.ReadAsStringAsync();
            Assert.True(payment.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Contains("PostingPeriod.Closed", body, StringComparison.Ordinal);
        }

        Assert.Equal(expensesBefore, await ScalarAsync<long>("SELECT count(*) FROM expenses WHERE shop_id = @shop", ("shop", shop.ShopId)));
        Assert.Equal(
            receiptsBefore,
            await ScalarAsync<long>("SELECT count(*) FROM payment_receipts WHERE shop_id = @shop", ("shop", shop.ShopId)));

        // The same payment dated in the open month posts, and so does the return of the June sale today.
        using (var current = await SendAsync(shop, HttpMethod.Post, $"/api/customers/{customerId}/payments",
            new { amount = 50m, paymentDate = "2026-07-02", notes = (string?)null, operationKey = "july-current" }))
        {
            Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        }

        var returnId = await ReturnAsync(shop, invoice);
        var saleReturn = await QueryAsync(db => db.SaleReturns.AsNoTracking().Where(r => r.Id == returnId)
            .Select(r => new { r.BusinessDate, r.SaleId }).SingleAsync());
        Assert.Equal(July2, saleReturn.BusinessDate);
        Assert.Equal(
            invoice,
            await QueryAsync(
                db => db.Sales.AsNoTracking().Where(x => x.Id == saleReturn.SaleId).Select(x => x.InvoiceNumber).SingleAsync()));

        // June's books did not move.
        Assert.Equal(juneSales, await JuneSalesDatasetAsync(shop));
        Assert.Equal(junePnl, await ProfitLossBodyAsync(shop, June1, June30));
    }

    [Fact]
    public async Task ExpenseCorrection_FencesBothMonths_InOrder()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 7, 2, 6, 0));

        async Task<Guid> RecordAsync(string date)
        {
            using var response = await SendAsync(shop, HttpMethod.Post, "/api/expenses",
                new { categoryName = "Rent", amount = 500m, paidTo = "Landlord", description = (string?)null, expenseDate = date });
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.Created, body);
            return JsonElement.Parse(body).GetProperty("id").GetGuid();
        }

        Task<HttpResponseMessage> CorrectAsync(Guid id, string date) =>
            SendAsync(shop, HttpMethod.Post, $"/api/expenses/{id}/correct",
                new { categoryName = "Rent", amount = 600m, paidTo = "Landlord", description = (string?)null, expenseDate = date });

        // Both months open: a June expense corrected into July succeeds.
        var moved = await RecordAsync("2026-06-20");
        using (var ok = await CorrectAsync(moved, "2026-07-02"))
        {
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        Assert.True(await ScalarAsync<bool>("SELECT is_voided FROM expenses WHERE id = @id", ("id", moved)));

        // The original sits in a closed month: the correction is refused whatever its new date.
        var stuck = await RecordAsync("2026-06-21");
        using (var closed = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/close",
            Transition("books final", "expense-close")))
        {
            Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        }

        using (var refused = await CorrectAsync(stuck, "2026-07-02"))
        {
            var body = await refused.Content.ReadAsStringAsync();
            Assert.True(refused.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Contains("PostingPeriod.Closed", body, StringComparison.Ordinal);
        }

        Assert.False(await ScalarAsync<bool>("SELECT is_voided FROM expenses WHERE id = @id", ("id", stuck)));

        // A new date in the closed month is refused too, for an original in an open month.
        var open = await RecordAsync("2026-07-01");
        using (var intoClosed = await CorrectAsync(open, "2026-06-30"))
        {
            Assert.Equal(HttpStatusCode.Conflict, intoClosed.StatusCode);
        }

        Assert.False(await ScalarAsync<bool>("SELECT is_voided FROM expenses WHERE id = @id", ("id", open)));
    }

    [Fact]
    public async Task StockPostings_IntoAClosedMonth_AreRefused_PerRowForBulkIntake()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        Clock.Set(Utc(2026, 6, 15, 6, 0));
        var invoice = await SellAsync(shop, stock);
        Clock.Set(Utc(2026, 7, 2, 6, 0));
        using (var closed = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/close",
            Transition("books final", "stock-close")))
        {
            Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        }

        object Row(string id, string performedAt) => new
        {
            clientRowId = id,
            itemName = $"Closed Item {id}",
            barcode = $"CL-{Guid.NewGuid():N}",
            itemDescription = (string?)null,
            uom = "pcs",
            batchNumber = $"CB-{id}",
            quantity = 5m,
            totalPurchaseCost = 400m,
            mrp = 120m,
            salesPrice = 100m,
            taxRatePercent = 18m,
            taxIncluded = false,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            referenceNumber = (string?)null,
            notes = (string?)null,
            performedAt,
        };

        // Bulk intake fences per row: the June-dated row is held back, the July row commits.
        using (var bulk = await SendAsync(shop, HttpMethod.Post, "/api/inventory/inbound/batch",
            new
            {
                operationKey = "closed-bulk",
                items = new[] { Row(
                "june",
                "2026-06-20T06:00:00Z"), Row("july", "2026-07-02T06:00:00Z") }
            }))
        {
            var body = await bulk.Content.ReadAsStringAsync();
            Assert.True(bulk.IsSuccessStatusCode, body); // 207 when only some rows commit
            var json = JsonElement.Parse(body);
            Assert.Equal(1, json.GetProperty("successCount").GetInt32());
            Assert.Equal("july", json.GetProperty("succeeded")[0].GetProperty("clientRowId").GetString());
            Assert.Contains("PostingPeriod.Closed", json.GetProperty("failed").GetRawText(), StringComparison.Ordinal);
        }

        using (var single = await SendAsync(shop, HttpMethod.Post, "/api/inventory/inbound", Row("single", "2026-06-20T06:00:00Z")))
        {
            Assert.Equal(HttpStatusCode.Conflict, single.StatusCode);
        }

        Clock.Set(Utc(2026, 6, 20, 6, 0));
        using (var adjust = await SendAsync(shop, HttpMethod.Post, $"/api/inventory/batches/{stock.BatchId}/adjust",
            new
            {
                direction = (int)InventoryAdjustmentDirection.Decrease,
                reason = (int)InventoryAdjustmentReason.Damaged,
                quantity = 1m,
                performedAt = (DateTimeOffset?)null,
                notes = "x"
            }))
        {
            Assert.Equal(HttpStatusCode.Conflict, adjust.StatusCode);
        }

        using (var voided = await SendAsync(shop, HttpMethod.Post, $"/api/inventory/batches/{stock.BatchId}/void"))
        {
            var body = await voided.Content.ReadAsStringAsync();
            Assert.True(voided.StatusCode == HttpStatusCode.Conflict, $"Expected closed-period409, got {voided.StatusCode}: {body}");
            Assert.Contains("PostingPeriod.Closed", body, StringComparison.Ordinal);
        }
        using (var returned = await SendAsync(shop, HttpMethod.Post, $"/api/sales/{await SaleIdAsync(invoice)}/returns", new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            items = new[] { new { saleItemId = await SaleLineIdAsync(
                invoice), quantity = 1m, lineType = (int)SaleLineType.Goods, condition = (int)SaleReturnCondition.Restockable } },
        }))
        {
            var body = await returned.Content.ReadAsStringAsync();
            Assert.True(returned.StatusCode == HttpStatusCode.Conflict, body);
            Assert.Contains("PostingPeriod.Closed", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task LateOfflineInvoice_RequiresExplicitResolution()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);

        // The till reserves its range on 28 June (valid to 5 July) and issues the invoice at 23:00 IST on 30 June.
        Clock.Set(Utc(2026, 6, 28, 6, 0));
        using var reserved = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/sales/invoice-leases/reserve",
            new { deviceId = "till-1", blockSize = 25 });
        reserved.EnsureSuccessStatusCode();
        var lease = await reserved.Content.ReadFromJsonAsync<JsonElement>();
        var invoice =
            $"{lease.GetProperty("prefix").GetString()}{lease.GetProperty("rangeStart").GetInt32().ToString($"D{lease.GetProperty("numberPadding").GetInt32()}", CultureInfo.InvariantCulture)}";
        var soldAt = Utc(2026, 6, 30, 17, 30);
        var payload = OfflinePayload("late-1", invoice, stock, soldAt, shop.UserId);

        // June closes on 2 July, before the device syncs (still inside the lease and the skew rules).
        Clock.Set(Utc(2026, 7, 2, 6, 0));
        using (var closed = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/close",
            Transition("books final", "late-close")))
        {
            Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        }

        var held = await OfflineSyncAsync(shop, payload);
        Assert.Equal("NeedsReview", held.GetProperty("status").GetString());
        Assert.Equal("PostingPeriod.Closed", held.GetProperty("errors")[0].GetProperty("code").GetString());
        var caseId = held.GetProperty("reviewCaseId").GetGuid();
        Assert.Equal(0, await ScalarAsync<long>("SELECT count(*) FROM sales WHERE shop_id = @shop", ("shop", shop.ShopId)));
        Assert.Equal(
            0,
            await ScalarAsync<long>(
                "SELECT count(*) FROM stock_transactions WHERE shop_id = @shop AND transaction_type = 'Out'",
                ("shop", shop.ShopId)));

        using var detailResponse = await SendAsync(shop, HttpMethod.Get, $"/api/offline-reconciliation/{caseId}");
        var detail = await detailResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ClosedPeriodReview", detail.GetProperty("issueType").GetString());
        Assert.Contains("RetryHistoricalLease", detail.GetProperty("availableActions").EnumerateArray().Select(a => a.GetString()));
        var version = detail.GetProperty("version").GetUInt32();

        // Replaying while the month is closed is refused and the case stays open.
        using (var blocked = await ResolveRetryAsync(shop, caseId, version, "retry-closed"))
        {
            var blockedBody = await blocked.Content.ReadAsStringAsync();
            Assert.True(blocked.StatusCode == HttpStatusCode.Conflict, blockedBody);
            Assert.Contains("PostingPeriod.Closed", blockedBody, StringComparison.Ordinal);
        }

        Assert.Equal(0, await ScalarAsync<long>("SELECT count(*) FROM sales WHERE shop_id = @shop", ("shop", shop.ShopId)));
        using (var again = await SendAsync(shop, HttpMethod.Get, $"/api/offline-reconciliation/{caseId}"))
        {
            var current = await again.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Open", current.GetProperty("status").GetString());
            version = current.GetProperty("version").GetUInt32();
        }

        // An owner reopens June; the same case now posts the original invoice on its original date.
        using (var reopened = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/posting-periods/2026-06/reopen",
            Transition("late invoice", "late-reopen")))
        {
            Assert.Equal(HttpStatusCode.OK, reopened.StatusCode);
        }

        // A device resend of the same envelope does not post past the open case.
        var resent = await OfflineSyncAsync(shop, payload);
        Assert.Equal("NeedsReview", resent.GetProperty("status").GetString());
        Assert.Equal(caseId, resent.GetProperty("reviewCaseId").GetGuid());
        Assert.Equal(0, await ScalarAsync<long>("SELECT count(*) FROM sales WHERE shop_id = @shop", ("shop", shop.ShopId)));
        using (var retried = await ResolveRetryAsync(shop, caseId, version, "retry-open"))
        {
            var retriedBody = await retried.Content.ReadAsStringAsync();
            Assert.True(retried.StatusCode == HttpStatusCode.OK, retriedBody);
        }

        Assert.Equal(invoice, await ScalarAsync<string>("SELECT invoice_number FROM sales WHERE shop_id = @shop", ("shop", shop.ShopId)));
        Assert.Equal(
            new DateOnly(2026, 6, 30),
            await ScalarAsync<DateOnly>("SELECT business_date FROM sales WHERE shop_id = @shop", ("shop", shop.ShopId)));
        Assert.Equal(soldAt, await ScalarAsync<DateTimeOffset>("SELECT sold_at FROM sales WHERE shop_id = @shop", ("shop", shop.ShopId)));
    }
}
