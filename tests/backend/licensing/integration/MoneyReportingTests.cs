using System.Globalization;
using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// MoneyReporting: provider money report over immutable licensing payment and refund facts. Real PostgreSQL, real merchant
/// and licensing APIs, the local payment simulator, local manual-receipt fixtures and a fixed business clock.
/// Fixture money only: nothing here proves a live provider capture or any bank settlement.
/// </summary>
public sealed partial class MoneyReportingTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    internal static readonly DateTimeOffset Instant = RefundApprovalTests.Instant;
    internal const string Route = "/api/admin/reports/money";

    [Fact]
    public async Task VerifiedPackageCountsOnce()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant, ManualPaymentTests.Settings);
        var package = await fixture.PackageAsync(3, ["North Branch", "South Branch", "East Branch"]);
        var (purchase, _) = await PurchaseAsync(package, "Month");
        await RefundRequestTests.DrainAsync(fixture);
        var manual = await fixture.PackageAsync(1, ["Manual Branch"]);
        var manualQuote = await AcceptAsync(manual, await FirstQuoteAsync(manual, "Month"));
        var comp = await fixture.PackageAsync(1, ["Courtesy Branch"]);
        await GrantComplimentaryAsync(fixture, comp);
        var trial = await fixture.PackageAsync(1, ["Trial Branch"]);
        await FreshPaidStartTests.ApplyTrialAsync(fixture, trial.Payer);
        using var billing = await SeededBillingAsync(fixture);
        using (var receipt = await ComplimentaryGrantFixture.PostAsync(billing, ManualPaymentTests.Path(manualQuote),
                   ManualPaymentTests.Receipt(manualQuote, Instant.AddMinutes(-5))))
            Assert.Equal(HttpStatusCode.Created, receipt.StatusCode);

        // The facts the report reads: one provider capture for three shops, one manual receipt, one free grant, one trial.
        Assert.Equal(1L, await fixture.CountAsync("verified_payments"));
        Assert.Equal(1L, await fixture.CountAsync("manual_payment_receipts"));
        Assert.Equal(4L, await fixture.CountAsync("payment_fulfilment_shops"));
        Assert.Equal(1L, await fixture.CountAsync("complimentary_grants"));
        Assert.Equal(1L, await fixture.CountAsync("trial_history", $"account_id = '{trial.Account:D}'"));
        Assert.True(await fixture.CountAsync("payment_confirmations") >= 2);
        var provider = (long)(await fixture.ScalarAsync("SELECT amount_paise FROM verified_payments"))!;
        var received = (long)(await fixture.ScalarAsync("SELECT amount_paise FROM manual_payment_receipts"))!;

        var report = await ReadReportAsync(billing, Window(Instant.AddDays(-1), Instant.AddDays(1)));
        AssertContractShape(report);
        AssertPaidTotals(report.GetProperty("summary"), provider + received, 2);
        var receipts = Items(report, "Receipt");
        Assert.Equal(2, receipts.Length);
        var gateway = Assert.Single(receipts, row => row.GetProperty("source").GetString() == "Provider");
        Assert.Equal(purchase.OrderId, gateway.GetProperty("orderId").GetGuid());
        Assert.Equal(3, gateway.GetProperty("shopCount").GetInt32());
        Assert.Equal("ProviderCapture", gateway.GetProperty("provenanceBasis").GetString());
        Assert.Equal(manualQuote.OrderId, Assert.Single(receipts, row => row.GetProperty("source").GetString() == "Manual")
            .GetProperty("orderId").GetGuid());
        Assert.DoesNotContain(report.GetProperty("items").EnumerateArray(), row =>
            row.GetProperty("accountId").GetGuid() == comp.Account || row.GetProperty("accountId").GetGuid() == trial.Account);
        await AssertNoMoneyAsync(billing, comp.Account);
        await AssertNoMoneyAsync(billing, trial.Account);

        var empty = await ReadReportAsync(billing, Window(Instant.AddDays(-30), Instant.AddDays(-20)));
        Assert.Equal("0", Paise(empty.GetProperty("summary"), "verifiedGross"));
        AssertSettlementUnavailable(empty.GetProperty("summary"));
        Assert.Empty(empty.GetProperty("items").EnumerateArray());
    }

    private static void AssertPaidTotals(JsonElement summary, long gross, int count)
    {
        Assert.Equal(gross.ToString(CultureInfo.InvariantCulture), Paise(summary, "verifiedGross"));
        Assert.Equal(count, summary.GetProperty("verifiedGross").GetProperty("count").GetInt32());
        Assert.Equal("0", Paise(summary, "confirmedRefunds"));
        Assert.Equal(gross.ToString(CultureInfo.InvariantCulture), Paise(summary, "netConfirmed"));
        AssertSettlementUnavailable(summary);
    }

    /// <summary>An access-only account (complimentary grant or trial) has no receipt, refund, order or forecast.</summary>
    private static async Task AssertNoMoneyAsync(SessionRefreshCookieBrowser billing, Guid account)
    {
        var scoped = await ReadReportAsync(billing, Window(Instant.AddDays(-1), Instant.AddDays(1)) + $"&accountId={account:D}");
        Assert.Equal("Account", scoped.GetProperty("scope").GetString());
        var summary = scoped.GetProperty("summary");
        AssertPaidTotals(summary, 0, 0);
        Assert.Equal("0", Paise(summary, "unpaidOrders"));
        Assert.Equal("0", Paise(summary, "forecast"));
        Assert.Empty(scoped.GetProperty("items").EnumerateArray());
    }

    internal static string Window(DateTimeOffset from, DateTimeOffset to, string currency = "INR") =>
        $"{Route}?from={Uri.EscapeDataString(from.UtcDateTime.ToString("O", CultureInfo.InvariantCulture))}" +
        $"&to={Uri.EscapeDataString(to.UtcDateTime.ToString("O", CultureInfo.InvariantCulture))}&currency={currency}";

    internal static async Task<JsonElement> ReadReportAsync(SessionRefreshCookieBrowser admin, string path)
    {
        using var response = await admin.SendAsync(HttpMethod.Get, path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {body}");
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    internal static string Paise(JsonElement summary, string section) =>
        summary.GetProperty(section).GetProperty("amountPaise").GetString()!;

    internal static JsonElement[] Items(JsonElement report, string kind) =>
        [.. report.GetProperty("items").EnumerateArray().Where(row => row.GetProperty("factKind").GetString() == kind)];

    internal static void AssertSettlementUnavailable(JsonElement summary)
    {
        var settlement = summary.GetProperty("bankSettlement");
        Assert.Equal("Unavailable", settlement.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, settlement.GetProperty("amountPaise").ValueKind);
    }

    /// <summary>The seeded catalogue manager grants one shop free access for a month: an access fact, never money.</summary>
    private static async Task GrantComplimentaryAsync(SubscriptionRenewalFixture fixture, Package package)
    {
        var trial = fixture.Checkout.Trial;
        using var manager = await trial.Catalogue.SignInOperatorAsync(trial.CatalogueManagerSeed!);
        await LicenceNoticePlanningTests.GrantComplimentaryAsync(manager, package.Account, package.Shops[0].ShopId, Instant.AddDays(1),
            Instant.AddDays(31));
    }

    /// <summary>
    /// The pooled template's seeded operator, granted Billing beside its catalogue grant and signed in again: no new
    /// invitation or MFA enrollment. Call after catalogue setup; authority scenarios keep their own principals.
    /// </summary>
    internal static async Task<SessionRefreshCookieBrowser> SeededBillingAsync(SubscriptionRenewalFixture fixture)
    {
        var trial = fixture.Checkout.Trial;
        await trial.Catalogue.GrantAsync(AuditHistoryTests.Invitee, CatalogueAdminFixture.Manager, "billing");
        return await trial.Catalogue.SignInOperatorAsync(trial.CatalogueManagerSeed!);
    }
}
