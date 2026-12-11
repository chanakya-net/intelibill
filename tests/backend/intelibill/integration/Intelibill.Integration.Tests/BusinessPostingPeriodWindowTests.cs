using System.Net;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class BusinessPostingPeriodWindowTests(PostgreSqlTestFixture fixture) : BusinessPostingPeriodTestBase(fixture)
{
    [Fact]
    public async Task IstEarlyMorning_BelongsToLocalDay()
    {
        using var shop = await OpenShopAsync();
        await ConfigureTallyAsync(shop);
        var stock = await StockAsync(shop);

        Clock.Set(Utc(2026, 10, 20, 20, 30));
        await SellAsync(shop, stock);

        Assert.Single(await SalesListAsync(shop, Oct21, Oct21));
        Assert.Empty(await SalesListAsync(shop, Oct20, Oct20));

        using var dashboard = await GetJsonAsync(shop, "/api/dashboard?from=2026-10-20&to=2026-10-21");
        var buckets = dashboard.RootElement.GetProperty("salesTrendSeries").EnumerateArray()
            .Where(p => p.GetProperty("amount").GetDecimal() > 0m)
            .Select(p => p.GetProperty("date").GetString()!)
            .ToArray();
        Assert.Equal(["2026-10-21"], buckets);

        var vouchers = await TallyVouchersAsync(shop, Oct21, Oct21);
        Assert.Equal("20261021", Assert.Single(vouchers, v => v.Type == "Sales").Date);
        Assert.Empty(await TallyVouchersAsync(shop, Oct20, Oct20));
    }

    [Fact]
    public async Task ExactLocalMidnight_StartsNewDay()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);

        Clock.Set(Utc(2026, 10, 20, 18, 29, 59));
        var before = await SellAsync(shop, stock);
        Clock.Set(Utc(2026, 10, 20, 18, 30, 0));
        var after = await SellAsync(shop, stock);

        Assert.Equal([before], (await SalesListAsync(shop, Oct20, Oct20)).Select(s => s.InvoiceNumber).ToArray());
        Assert.Equal([after], (await SalesListAsync(shop, Oct21, Oct21)).Select(s => s.InvoiceNumber).ToArray());
        var both = (await SalesListAsync(shop, Oct20, Oct21)).Select(s => s.InvoiceNumber).OrderBy(n => n).ToArray();
        Assert.Equal(new[] { before, after }.OrderBy(n => n).ToArray(), both);
    }

    [Fact]
    public async Task FiscalYearBoundary_SplitsAtIstMidnight()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);
        var customerId = await AddCustomerAsync(shop);

        Clock.Set(Utc(2026, 3, 31, 18, 29, 59));
        var march = await SellAsync(shop, stock, customerId, paid: 18m);
        Clock.Set(Utc(2026, 3, 31, 18, 30, 0));
        var april = await SellAsync(shop, stock, customerId, paid: 18m);

        Assert.Contains("/2526/", march, StringComparison.Ordinal);
        Assert.Contains("/2627/", april, StringComparison.Ordinal);

        var stored = await QueryAsync(async db =>
        {
            var sales = await db.Sales.AsNoTracking()
                .Where(s => s.InvoiceNumber == march || s.InvoiceNumber == april)
                .ToDictionaryAsync(s => s.InvoiceNumber);
            var ledger = await db.CustomerLedgerEntries.AsNoTracking()
                .Where(e => e.EntryType == CustomerLedgerEntryType.SaleDue)
                .ToListAsync();
            return (sales, ledger);
        });
        Assert.Equal(new DateOnly(2026, 3, 31), stored.sales[march].BusinessDate);
        Assert.Equal(new DateOnly(2026, 4, 1), stored.sales[april].BusinessDate);
        Assert.Equal(
            new[] { new DateOnly(2026, 3, 31), new DateOnly(2026, 4, 1) },
            stored.ledger.Select(e => e.EntryDate).OrderBy(d => d).ToArray());
    }

    [Fact]
    public async Task TimezoneChange_DoesNotRewritePostedDates()
    {
        using var shop = await OpenShopAsync();
        await ConfigureTallyAsync(shop);
        var stock = await StockAsync(shop);
        Clock.Set(Utc(2026, 10, 20, 20, 30));
        var invoice = await SellAsync(shop, stock);

        await using (var connection = new NpgsqlConnection(_factory.RuntimeConnectionString))
        {
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await using (var scope = new NpgsqlCommand(
                "SELECT set_config('app.active_shop_id', @shop, true), set_config('app.current_user_id', @user, true)",
                connection, transaction))
            {
                scope.Parameters.AddWithValue("shop", shop.ShopId.ToString());
                scope.Parameters.AddWithValue("user", shop.UserId.ToString());
                await scope.ExecuteNonQueryAsync();
            }

            await using var update = new NpgsqlCommand("UPDATE shops SET business_time_zone = 'UTC'", connection, transaction);
            Assert.Equal(1, await update.ExecuteNonQueryAsync());
            await transaction.CommitAsync();
        }

        Assert.Equal("UTC", await QueryAsync(db => db.Shops.AsNoTracking()
            .Where(s => s.Id == shop.ShopId).Select(s => s.BusinessTimeZoneId).SingleAsync()));

        Assert.Equal([invoice], (await SalesListAsync(shop, Oct21, Oct21)).Select(s => s.InvoiceNumber).ToArray());
        Assert.Empty(await SalesListAsync(shop, Oct20, Oct20));
        Assert.Equal("20261021", Assert.Single(await TallyVouchersAsync(shop, Oct21, Oct21), v => v.Type == "Sales").Date);

        using var report = await GetJsonAsync(shop, "/api/sales/profit-loss?from=2026-10-21&to=2026-10-21&pageSize=100");
        Assert.Equal(1, report.RootElement.GetProperty("summary").GetProperty("invoiceCount").GetInt32());

        Assert.Equal(new DateOnly(2026, 10, 21), await QueryAsync(db => db.Sales.AsNoTracking()
            .Where(s => s.InvoiceNumber == invoice).Select(s => s.BusinessDate).SingleAsync()));
    }

    [Fact]
    public async Task JuneSaleJulyReturn_ExportsInOwnPeriods()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);

        Clock.Set(Utc(2026, 6, 15, 6, 0));
        var invoice = await SellAsync(shop, stock);
        // 20:00Z on 30 June is 01:30 IST on 1 July: July in the shop's zone, still June in UTC.
        Clock.Set(Utc(2026, 6, 30, 20, 0));
        await ReturnAsync(shop, invoice);

        Assert.Equal([invoice], (await XlsxSaleNumbersAsync(shop, June1, June30)).ToArray());
        Assert.Empty(await XlsxAdjustmentRowsAsync(shop, June1, June30));

        Assert.Empty(await XlsxSaleNumbersAsync(shop, July1, July31));
        var july = Assert.Single(await XlsxAdjustmentRowsAsync(shop, July1, July31));
        Assert.Equal(("Return", invoice), (july.Entry, july.Invoice));
    }

    [Fact]
    public async Task AugustVoid_ReversesJulyReturnInAugust()
    {
        using var shop = await OpenShopAsync();
        var stock = await StockAsync(shop);

        Clock.Set(Utc(2026, 6, 15, 6, 0));
        var invoice = await SellAsync(shop, stock);
        // 20:00Z on 30 June is 01:30 IST on 1 July: July in the shop's zone, still June in UTC.
        Clock.Set(Utc(2026, 6, 30, 20, 0));
        var returnId = await ReturnAsync(shop, invoice);
        // 19:00Z on 31 July is 00:30 IST on 1 August: August in the shop's zone, still July in UTC.
        Clock.Set(Utc(2026, 7, 31, 19, 0));
        using (var voided = await SendAsync(shop, HttpMethod.Post, $"/api/sales/returns/{returnId}/void", new { reason = "Wrong invoice" }))
        {
            Assert.Equal(HttpStatusCode.NoContent, voided.StatusCode);
        }

        Assert.Equal(["Return"], (await XlsxAdjustmentRowsAsync(shop, July1, July31)).Select(r => r.Entry).ToArray());
        var august = Assert.Single(await XlsxAdjustmentRowsAsync(shop, Aug1, Aug31));
        Assert.Equal(("Void reversal", invoice), (august.Entry, august.Invoice));
        Assert.Empty(await XlsxAdjustmentRowsAsync(shop, June1, June30));
        Assert.Equal([invoice], (await XlsxSaleNumbersAsync(shop, June1, June30)).ToArray());
    }

    private static async Task ConfigureTallyAsync(Shop shop)
    {
        using var configured = await SendAsync(shop, HttpMethod.Put, $"/api/shops/{shop.ShopId}/tally-settings",
            new { companyName = "Business Period QA", expectedVersion = 0 });
        configured.EnsureSuccessStatusCode();
    }
}
