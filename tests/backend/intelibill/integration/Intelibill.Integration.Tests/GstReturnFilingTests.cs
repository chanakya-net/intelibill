using System.Net;
using System.Text.Json;
using ErrorOr;
using Intelibill.Domain.Enums;
using Npgsql;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class GstReturnFilingTests(PostgreSqlTestFixture fixture) : GstReturnTestBase(fixture)
{
    [Fact]
    public async Task FileGstr1_ClosesPostingMonth_RecordsEvents_AndIsTerminalAndIdempotent()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        Clock.Set(Utc(2026, 10, 15, 9, 0));
        await SellAsync(shop, stock);

        Clock.Set(Utc(2026, 11, 5, 10, 0));
        using var overviewDoc = await GetJsonAsync(shop, "/api/gst-returns/periods?fiscalYear=2026");
        var overview = overviewDoc.RootElement;
        Assert.Equal(2026, overview.GetProperty("fiscalYear").GetInt32());
        Assert.True(overview.GetProperty("applicable").GetBoolean());
        Assert.Equal("Monthly", overview.GetProperty("filingFrequency").GetString());
        Assert.Equal(24, overview.GetProperty("periods").GetArrayLength());

        var octStart = new DateOnly(2026, 10, 1);
        var hash = await ComputeCurrentHashAsync(shop, GstReturnType.Gstr1, GstPeriodKind.Month, octStart);

        var prepared = await PrepareReturnAsync(shop, "gstr1", "2026-10", hash, "prep-oct-1");
        Assert.Equal("Prepared", prepared.GetProperty("status").GetString());
        Assert.Equal(hash, prepared.GetProperty("preparedHash").GetString());
        Assert.Single(prepared.GetProperty("events").EnumerateArray());

        var filed = await FileReturnAsync(shop, "gstr1", "2026-10", hash, new DateOnly(2026, 11, 5), ValidArn, "file-oct-1");
        Assert.Equal("Filed", filed.GetProperty("status").GetString());
        Assert.Equal(ValidArn, filed.GetProperty("arn").GetString());
        Assert.Equal(hash, filed.GetProperty("filedHash").GetString());
        Assert.Equal(2, filed.GetProperty("events").GetArrayLength());

        // Idempotent replay with same operation key returns the committed result.
        var replayed = await FileReturnAsync(shop, "gstr1", "2026-10", hash, new DateOnly(2026, 11, 5), ValidArn, "file-oct-1");
        Assert.Equal("Filed", replayed.GetProperty("status").GetString());
        Assert.Equal(ValidArn, replayed.GetProperty("arn").GetString());

        // October posting period was closed in the same transaction.
        Assert.Equal(2, await ScalarAsync<int>(
            "SELECT state FROM posting_periods WHERE shop_id = @shop AND start_date = @start",
            ("shop", shop.ShopId),
            ("start", octStart)));
        var closeReason = await ScalarAsync<string>(
            "SELECT reason FROM posting_period_events WHERE shop_id = @shop AND action = 1",
            ("shop", shop.ShopId));
        Assert.Contains(ValidArn, closeReason, StringComparison.Ordinal);

        // Filed is terminal: another file or prepare with a new operation key is refused.
        using var rePrepare = await SendAsync(shop, HttpMethod.Post, "/api/gst-returns/gstr1/2026-10/prepare", new
        {
            expectedHash = hash,
            operationKey = "prep-after-filed",
        });
        Assert.Equal(HttpStatusCode.Conflict, rePrepare.StatusCode);
        Assert.Contains("GstReturn.AlreadyFiled", await rePrepare.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Events table is protected by the immutability trigger.
        await using var conn = new NpgsqlConnection(_factory.MigratorConnectionString);
        await conn.OpenAsync();
        await using var mutate = new NpgsqlCommand(
            "UPDATE gst_return_period_events SET reason = 'tampered' WHERE shop_id = @shop",
            conn);
        mutate.Parameters.AddWithValue("shop", shop.ShopId);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => mutate.ExecuteNonQueryAsync());
        Assert.Equal("23514", ex.SqlState);
    }

    [Fact]
    public async Task InFlightPostingRacesGstr1Filing_CommittedBeforeFilingOrRefusedAfter()
    {
        using var shop = await OpenShopAsync();
        var customerId = await AddCustomerAsync(shop);
        var octStart = new DateOnly(2026, 10, 1);
        var oct31 = new DateOnly(2026, 10, 31);

        Clock.Set(Utc(2026, 11, 5, 10, 0));
        var hash = await ComputeCurrentHashAsync(shop, GstReturnType.Gstr1, GstPeriodKind.Month, octStart);
        await PrepareReturnAsync(shop, "gstr1", "2026-10", hash, "race-prep");

        // Schedule A: posting holds FOR SHARE on October; filing waits until the posting commits, then closes October.
        await using (var posting = await PostingTx.BeginAsync(_factory.Services, shop.ShopId))
        {
            Assert.False((await posting.AuthorizeAsync(shop.ShopId, oct31)).IsError);
            var filing = Task.Run(() => SendAsync(shop, HttpMethod.Post, "/api/gst-returns/gstr1/2026-10/file", new
            {
                expectedHash = hash,
                arn = ValidArn,
                filedOn = "2026-11-05",
                operationKey = "race-file-a",
            }));
            await WaitUntilBlockedOnPeriodAsync(Waiter.Close);
            Assert.False(filing.IsCompleted);

            await posting.AddLedgerAsync(shop, customerId, oct31);
            await posting.CommitAsync();

            using var response = await filing.WaitAsync(TimeSpan.FromSeconds(30));
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        }

        Assert.Equal(1, await LedgerRowsAsync(shop, customerId));
        Assert.Equal(2, await ScalarAsync<int>(
            "SELECT state FROM posting_periods WHERE shop_id = @shop AND start_date = @start",
            ("shop", shop.ShopId),
            ("start", octStart)));

        // Schedule B: once filed and closed, a new posting for 31 October is refused with PostingPeriod.Closed.
        await using var latePosting = await PostingTx.BeginAsync(_factory.Services, shop.ShopId);
        var refused = await latePosting.AuthorizeAsync(shop.ShopId, oct31);
        Assert.True(refused.IsError);
        Assert.Equal(ErrorType.Conflict, refused.FirstError.Type);
        Assert.Equal("PostingPeriod.Closed", refused.FirstError.Code);
        await latePosting.RollbackAsync();
    }
}
