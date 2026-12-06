using System.Net;
using Intelibill.Domain.Enums;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class GstReturnVoidLockTests(PostgreSqlTestFixture fixture) : GstReturnTestBase(fixture)
{
    [Fact]
    public async Task VoidReturn_WhenCreditNoteIsInFiledGstr1_RefusesBeforeAndAfterAcknowledgedReopen()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        var juneStart = new DateOnly(2026, 6, 1);

        Clock.Set(Utc(2026, 6, 10, 9, 0));
        var invoiceNumber = await SellAsync(shop, stock);

        Clock.Set(Utc(2026, 6, 15, 10, 0));
        var saleReturnId = await ReturnAsync(shop, invoiceNumber);

        // Move to July, prepare & file June GSTR-1 (closes June).
        Clock.Set(Utc(2026, 7, 5, 10, 0));
        var hash = await ComputeCurrentHashAsync(shop, GstReturnType.Gstr1, GstPeriodKind.Month, juneStart);
        await PrepareReturnAsync(shop, "gstr1", "2026-06", hash);
        await FileReturnAsync(shop, "gstr1", "2026-06", hash, new DateOnly(2026, 7, 5), ValidArn);

        // Direct void attempt while June is closed & filed -> GstReturn.DocumentInFiledReturn.
        using var refusedClosed = await SendAsync(shop, HttpMethod.Post, $"/api/sales/returns/{saleReturnId}/void", new
        {
            reason = "Void after GSTR-1 filed",
        });
        Assert.Equal(HttpStatusCode.Conflict, refusedClosed.StatusCode);
        Assert.Contains("GstReturn.DocumentInFiledReturn", await refusedClosed.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Even after owner reopens June with acknowledgement, voiding a return whose note was filed stays refused.
        using var reopened = await SendAsync(shop, HttpMethod.Post, "/api/posting-periods/2026-06/reopen", new
        {
            reason = "Late offline sync",
            operationKey = "reopen-june-ack",
            acknowledgeFiledReturn = true,
        });
        Assert.Equal(HttpStatusCode.OK, reopened.StatusCode);

        using var refusedReopened = await SendAsync(shop, HttpMethod.Post, $"/api/sales/returns/{saleReturnId}/void", new
        {
            reason = "Void after acknowledged reopen",
        });
        Assert.Equal(HttpStatusCode.Conflict, refusedReopened.StatusCode);
        Assert.Contains("GstReturn.DocumentInFiledReturn", await refusedReopened.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Nothing moved: return is still active, credit note still Issued, only the original negative line exists.
        Assert.False(await ScalarAsync<bool>(
            "SELECT is_voided FROM sale_returns WHERE shop_id = @shop AND id = @id",
            ("shop", shop.ShopId),
            ("id", saleReturnId)));
        Assert.Equal("Issued", await ScalarAsync<string>(
            "SELECT credit_note_status FROM sale_returns WHERE shop_id = @shop AND id = @id",
            ("shop", shop.ShopId),
            ("id", saleReturnId)));
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM gst_outward_lines WHERE shop_id = @shop AND sale_return_id = @id",
            ("shop", shop.ShopId),
            ("id", saleReturnId)));
    }

    [Fact]
    public async Task VoidReturn_WhenB2bCreditNoteIsInFiledIff_RefusesEvenThoughPostingMonthStaysOpen()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        var b2bCustomerId = await AddRegisteredCustomerAsync(shop);
        var octStart = new DateOnly(2026, 10, 1);

        Clock.Set(Utc(2026, 10, 1, 8, 0));
        await DeclareQrmpAsync(shop, octStart);

        Clock.Set(Utc(2026, 10, 10, 9, 0));
        var invoiceNumber = await SellAsync(shop, stock, customerId: b2bCustomerId, paid: 118m);

        Clock.Set(Utc(2026, 10, 15, 10, 0));
        var saleReturnId = await ReturnAsync(shop, invoiceNumber);

        Clock.Set(Utc(2026, 11, 5, 10, 0));
        var iffHash = await ComputeCurrentHashAsync(shop, GstReturnType.Iff, GstPeriodKind.Month, octStart);
        await PrepareReturnAsync(shop, "iff", "2026-10", iffHash);
        await FileReturnAsync(shop, "iff", "2026-10", iffHash, new DateOnly(2026, 11, 5), SecondValidArn);

        // October posting month is still open, yet voiding the B2B credit note reported in October IFF is refused.
        using var refused = await SendAsync(shop, HttpMethod.Post, $"/api/sales/returns/{saleReturnId}/void", new
        {
            reason = "Void B2B return after IFF filed",
        });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("GstReturn.DocumentInFiledReturn", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.False(await ScalarAsync<bool>(
            "SELECT is_voided FROM sale_returns WHERE shop_id = @shop AND id = @id",
            ("shop", shop.ShopId),
            ("id", saleReturnId)));
    }
}
