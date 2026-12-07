using System.Net;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class GstReturnCarryForwardTests(PostgreSqlTestFixture fixture) : GstReturnTestBase(fixture)
{
    [Fact]
    public async Task QrmpFiledIff_CarriesForwardB2bOnly_WhileB2cRemainsInOriginalMonth()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        var b2bCustomerId = await AddRegisteredCustomerAsync(shop);
        var octStart = new DateOnly(2026, 10, 1);

        Clock.Set(Utc(2026, 10, 28, 8, 0));
        await DeclareQrmpAsync(shop, octStart);
        var numbers = await ReserveLeaseNumbersAsync(shop, 2);

        // Move to November (within the 7-day lease window) and file October IFF (must leave October posting month OPEN).
        Clock.Set(Utc(2026, 11, 2, 10, 0));
        var iffHash = await ComputeCurrentHashAsync(shop, GstReturnType.Iff, GstPeriodKind.Month, octStart);
        await PrepareReturnAsync(shop, "iff", "2026-10", iffHash);
        await FileReturnAsync(shop, "iff", "2026-10", iffHash, new DateOnly(2026, 11, 2), ValidArn);

        Assert.Equal(1, await ScalarAsync<int>(
            "SELECT state FROM posting_periods WHERE shop_id = @shop AND start_date = @start",
            ("shop", shop.ShopId),
            ("start", octStart)));

        // Sync offline B2B sale dated 30 Oct in November -> carried forward to 202611.
        var b2bInvoice = numbers[0];
        var b2bPayload = GstOfflinePayload(
            $"cli-b2b-{Guid.NewGuid():N}",
            b2bInvoice,
            stock,
            Utc(2026, 10, 30, 10, 0),
            shop.UserId,
            b2bCustomerId);
        var b2bSync = await OfflineSyncAsync(shop, b2bPayload);
        AssertOfflineSynced(b2bSync);

        // Sync offline B2C sale dated 30 Oct in November -> stays in 202610 (Q3 GSTR-1 not filed).
        var b2cInvoice = numbers[1];
        var b2cPayload = GstOfflinePayload(
            $"cli-b2c-{Guid.NewGuid():N}",
            b2cInvoice,
            stock,
            Utc(2026, 10, 30, 11, 0),
            shop.UserId);
        var b2cSync = await OfflineSyncAsync(shop, b2cPayload);
        AssertOfflineSynced(b2cSync);

        Assert.Equal(202611, await ScalarAsync<int>(
            "SELECT return_period FROM gst_outward_lines WHERE shop_id = @shop AND doc_number = @num",
            ("shop", shop.ShopId),
            ("num", b2bInvoice)));
        Assert.Equal(202610, await ScalarAsync<int>(
            "SELECT return_period FROM gst_outward_lines WHERE shop_id = @shop AND doc_number = @num",
            ("shop", shop.ShopId),
            ("num", b2cInvoice)));

        // Overview reports the carried-forward count on November IFF.
        using var overview = await GetJsonAsync(shop, "/api/gst-returns/periods?fiscalYear=2026");
        var novIff = overview.RootElement.GetProperty("periods").EnumerateArray()
            .Single(p => p.GetProperty("returnType").GetString() == "Iff"
                && p.GetProperty("period").GetString() == "2026-11");
        Assert.Equal(1, novIff.GetProperty("carriedForwardCount").GetInt32());
    }

    [Fact]
    public async Task ReopenAfterGstr1Filed_RequiresAcknowledgement_AndCarriesLateSaleForward()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        var octStart = new DateOnly(2026, 10, 1);

        Clock.Set(Utc(2026, 10, 28, 9, 0));
        await SellAsync(shop, stock);
        var numbers = await ReserveLeaseNumbersAsync(shop, 1);

        Clock.Set(Utc(2026, 11, 2, 10, 0));
        var hash = await ComputeCurrentHashAsync(shop, GstReturnType.Gstr1, GstPeriodKind.Month, octStart);
        await PrepareReturnAsync(shop, "gstr1", "2026-10", hash);
        await FileReturnAsync(shop, "gstr1", "2026-10", hash, new DateOnly(2026, 11, 2), ValidArn);

        // Reopen without acknowledgement is refused with GstReturn.PostingMonthFiled.
        using var refused = await SendAsync(shop, HttpMethod.Post, "/api/posting-periods/2026-10/reopen", new
        {
            reason = "Need to sync late offline bill",
            operationKey = "reopen-no-ack",
            acknowledgeFiledReturn = false,
        });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("GstReturn.PostingMonthFiled", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Reopen with acknowledgement succeeds and appends PostingReopenAcknowledged on October GSTR-1.
        using var ack = await SendAsync(shop, HttpMethod.Post, "/api/posting-periods/2026-10/reopen", new
        {
            reason = "Need to sync late offline bill",
            operationKey = "reopen-with-ack",
            acknowledgeFiledReturn = true,
        });
        var ackBody = await ack.Content.ReadAsStringAsync();
        Assert.True(ack.StatusCode == HttpStatusCode.OK, ackBody);

        using var detail = await GetJsonAsync(shop, "/api/gst-returns/gstr1/2026-10");
        var events = detail.RootElement.GetProperty("events").EnumerateArray().ToList();
        Assert.Contains(events, e =>
            e.GetProperty("action").GetString() == "PostingReopenAcknowledged"
            && e.GetProperty("reason").GetString() == "Need to sync late offline bill");

        // Late offline sale dated 30 Oct now posts and carries forward to November (202611).
        var lateInvoice = numbers[0];
        var lateSync = await OfflineSyncAsync(
            shop,
            GstOfflinePayload($"cli-late-{Guid.NewGuid():N}", lateInvoice, stock, Utc(2026, 10, 30, 10, 0), shop.UserId));
        AssertOfflineSynced(lateSync);
        Assert.Equal(202611, await ScalarAsync<int>(
            "SELECT return_period FROM gst_outward_lines WHERE shop_id = @shop AND doc_number = @num",
            ("shop", shop.ShopId),
            ("num", lateInvoice)));
    }
}
