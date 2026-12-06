using System.Net;
using Intelibill.Domain.Enums;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class GstReturnFiguresChangedTests(PostgreSqlTestFixture fixture) : GstReturnTestBase(fixture)
{
    [Fact]
    public async Task File_WhenOutwardLedgerChangesAfterPrepare_RefusesWithFiguresChanged_UntilRePrepared()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        var octStart = new DateOnly(2026, 10, 1);

        Clock.Set(Utc(2026, 10, 28, 9, 0));
        await SellAsync(shop, stock);
        var numbers = await ReserveLeaseNumbersAsync(shop, 1);

        // Prepare October GSTR-1 in November (October remains open until filing).
        Clock.Set(Utc(2026, 11, 2, 10, 0));
        var hashBefore = await ComputeCurrentHashAsync(shop, GstReturnType.Gstr1, GstPeriodKind.Month, octStart);
        await PrepareReturnAsync(shop, "gstr1", "2026-10", hashBefore, "prep-before");

        // A late offline sale dated 30 October posts before filing and changes October's outward ledger figures.
        var extraInvoice = numbers[0];
        var sync = await OfflineSyncAsync(
            shop,
            GstOfflinePayload($"cli-chg-{Guid.NewGuid():N}", extraInvoice, stock, Utc(2026, 10, 30, 10, 0), shop.UserId));
        AssertOfflineSynced(sync);

        // Filing against the stale prepared hash is refused with GstReturn.FiguresChanged.
        using var staleFile = await SendAsync(shop, HttpMethod.Post, "/api/gst-returns/gstr1/2026-10/file", new
        {
            expectedHash = hashBefore,
            arn = ValidArn,
            filedOn = "2026-11-02",
            operationKey = "file-stale",
        });
        Assert.Equal(HttpStatusCode.Conflict, staleFile.StatusCode);
        Assert.Contains("GstReturn.FiguresChanged", await staleFile.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Re-preparing with the updated hash and then filing succeeds.
        var hashAfter = await ComputeCurrentHashAsync(shop, GstReturnType.Gstr1, GstPeriodKind.Month, octStart);
        Assert.NotEqual(hashBefore, hashAfter);
        await PrepareReturnAsync(shop, "gstr1", "2026-10", hashAfter, "prep-after");
        var filed = await FileReturnAsync(shop, "gstr1", "2026-10", hashAfter, new DateOnly(2026, 11, 2), ValidArn, "file-after");
        Assert.Equal("Filed", filed.GetProperty("status").GetString());
        Assert.Equal(hashAfter, filed.GetProperty("filedHash").GetString());
    }
}
