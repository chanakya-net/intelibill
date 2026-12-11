using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;
using static Intelibill.Licensing.Integration.Tests.RefundApprovalTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class MoneyReportingTests
{
    /// <summary>
    /// Every page carries the whole selection's totals at the first page's frozen cutoff and seeks across equal
    /// timestamps on the complete fact key. A confirmation after the cutoff waits for a refresh; evidence recorded at
    /// or before it, committed after the first page, restarts the walk instead of mixing two snapshots.
    /// </summary>
    [Fact]
    public async Task PagesReconcileDuringConcurrentConfirmation()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var (first, request, _, _) = await RequestedAsync(fixture, 6000);
        var second = await fixture.PackageAsync(1, ["Second Account Branch"]);
        var third = await fixture.PackageAsync(1, ["Backdated Branch"]);
        using var billing = await SeededBillingAsync(fixture);
        var path = RequestPath(first.Account, request);
        var review = await PreviewAsync(billing, first.Account, request, 4500, "Preserve");
        await ReadAsync(await ApproveAsync(billing, first.Account, request, Command(review, 4500, "Preserve")), HttpStatusCode.Created);
        using (var timeout = await ComplimentaryGrantFixture.PostAsync(billing, path + "/simulator", new { outcome = "Timeout" }))
        {
            Assert.Equal(HttpStatusCode.OK, timeout.StatusCode);
        }

        await RefundReconciliationTests.PumpRefundsAsync(fixture);
        await PurchaseAsync(second, "Month");
        var full = Window(Instant.AddDays(-1), Instant.AddDays(1));

        fixture.At(Instant.AddMinutes(1));
        var page = await ReadReportAsync(billing, full + "&limit=1");
        var cursor = page.GetProperty("nextCursor").GetString()!;
        var again = await ReadReportAsync(billing, full + "&limit=1&after=" + cursor);
        var repeat = await ReadReportAsync(billing, full + "&limit=1&after=" + cursor);
        Assert.Equal(again.GetProperty("items").GetRawText(), repeat.GetProperty("items").GetRawText());
        Assert.Equal(page.GetProperty("summary").GetRawText(), repeat.GetProperty("summary").GetRawText());
        Assert.Equal(page.GetProperty("evaluatedAt").GetString(), repeat.GetProperty("evaluatedAt").GetString());
        await AssertForeignCursorsAsync(fixture, billing, cursor, first.Account);
        await AssertAccountScopesAsync(fixture, billing, first.Account, second.Account);

        // Confirmed after the frozen cutoff: the walk stays on its snapshot and still sees the refund as unknown.
        fixture.At(Instant.AddMinutes(2));
        using (var processed = await ComplimentaryGrantFixture.PostAsync(billing, path + "/simulator", new { outcome = "Processed" }))
        {
            Assert.Equal(HttpStatusCode.OK, processed.StatusCode);
        }

        await RefundReconciliationTests.PumpRefundsAsync(fixture);
        var rows = await WalkAsync(billing, full, page);
        Assert.Equal(3, rows.Count);
        Assert.Equal(3, rows.Select(Key).Distinct().Count());
        Assert.Equal("Unknown", Assert.Single(rows, row => row.GetProperty("factKind").GetString() == "Refund")
            .GetProperty("status").GetString());
        var refreshed = await ReadReportAsync(billing, full);
        Assert.Equal("4500", Paise(refreshed.GetProperty("summary"), "confirmedRefunds"));
        Assert.Equal(3, refreshed.GetProperty("items").GetArrayLength());

        // Evidence dated before the cutoff of an open walk, committed after its first page, forces a restart.
        fixture.At(Instant.AddMinutes(4));
        var stale = (await ReadReportAsync(billing, full + "&limit=1")).GetProperty("nextCursor").GetString()!;
        fixture.At(Instant.AddMinutes(3));
        await PurchaseAsync(third, "Month");
        await AssertRefusedAsync(billing, full + "&limit=1&after=" + stale, HttpStatusCode.Conflict, "Reporting.Restart");
    }

    /// <summary>Follows every cursor; each page repeats the first page's totals and evaluation instant exactly.</summary>
    private static async Task<List<JsonElement>> WalkAsync(SessionRefreshCookieBrowser billing, string full, JsonElement page)
    {
        var rows = new List<JsonElement>(page.GetProperty("items").EnumerateArray());
        var summary = page.GetProperty("summary").GetRawText();
        while (page.GetProperty("nextCursor").GetString() is { } next)
        {
            page = await ReadReportAsync(billing, full + "&limit=1&after=" + next);
            Assert.Equal(summary, page.GetProperty("summary").GetRawText());
            Assert.Single(page.GetProperty("items").EnumerateArray());
            rows.AddRange(page.GetProperty("items").EnumerateArray());
        }
        return rows;
    }

    /// <summary>Another selection, account, tampered token or another session of the same operator is refused.</summary>
    private static async Task AssertForeignCursorsAsync(
        SubscriptionRenewalFixture fixture,
        SessionRefreshCookieBrowser billing,
        string cursor,
        Guid account)
    {
        await AssertRefusedAsync(billing, Window(Instant.AddDays(-1), Instant.AddDays(2)) + "&after=" + cursor,
            HttpStatusCode.BadRequest, "Reporting.InvalidPage");
        await AssertRefusedAsync(billing, Window(Instant.AddDays(-1), Instant.AddDays(1)) + $"&accountId={account:D}&after=" + cursor,
            HttpStatusCode.BadRequest, "Reporting.InvalidPage");
        await AssertRefusedAsync(billing, Window(Instant.AddDays(-1), Instant.AddDays(1)) + "&after=" + cursor[..^4] + "AAAA",
            HttpStatusCode.BadRequest, "Reporting.InvalidPage");
        using var other = await fixture.Checkout.Trial.Catalogue.SignInOperatorAsync(fixture.Checkout.Trial.CatalogueManagerSeed!);
        await AssertRefusedAsync(other, Window(Instant.AddDays(-1), Instant.AddDays(1)) + "&limit=1&after=" + cursor,
            HttpStatusCode.BadRequest, "Reporting.InvalidPage");
    }

    /// <summary>Each account's totals reconcile with its own complete drill-down and never include the other account.</summary>
    private static async Task AssertAccountScopesAsync(
        SubscriptionRenewalFixture fixture,
        SessionRefreshCookieBrowser billing,
        Guid refunded,
        Guid other)
    {
        foreach (var account in new[] { refunded, other })
        {
            var scoped = await WalkAsync(billing, Window(Instant.AddDays(-1), Instant.AddDays(1)) + $"&accountId={account:D}",
                await ReadReportAsync(billing, Window(Instant.AddDays(-1), Instant.AddDays(1)) + $"&accountId={account:D}&limit=1"));
            Assert.All(scoped, row => Assert.Equal(account, row.GetProperty("accountId").GetGuid()));
            var paid = (long)(await fixture.ScalarAsync($"SELECT amount_paise FROM verified_payments WHERE account_id = '{account:D}'"))!;
            var report = await ReadReportAsync(billing, Window(Instant.AddDays(-1), Instant.AddDays(1)) + $"&accountId={account:D}");
            AssertNet(report, paid, 0, paid);
            Assert.Equal(1, report.GetProperty("summary").GetProperty("verifiedGross").GetProperty("count").GetInt32());
            Assert.Equal(account == refunded ? 2 : 1, scoped.Count);
            var uncertain = report.GetProperty("summary").GetProperty("uncertainRefunds");
            Assert.Equal(account == refunded ? 1 : 0, uncertain.GetArrayLength());
            Assert.Equal("0", Paise(report.GetProperty("summary"), "unpaidOrders"));
        }
    }

    private static string Key(JsonElement row) =>
        $"{row.GetProperty("eventAt").GetString()}|{row.GetProperty("factKind").GetString()}|{row.GetProperty("factId").GetString()}";
}
