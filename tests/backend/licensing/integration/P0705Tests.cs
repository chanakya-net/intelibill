using System.Globalization;
using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.P0308Fixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// P07-05: provider money report over immutable licensing payment and refund facts. Real PostgreSQL, real merchant
/// and licensing APIs, the local payment simulator, local manual-receipt fixtures and a fixed business clock.
/// Fixture money only: nothing here proves a live provider capture or any bank settlement.
/// </summary>
public sealed partial class P0705Tests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    internal static readonly DateTimeOffset Instant = P0609Tests.Instant;
    internal const string Route = "/api/admin/reports/money";

    [Fact]
    public async Task VerifiedPackageCountsOnce()
    {
        await using var fixture = await P0609Tests.StartAsync(database, Instant, P0306Tests.Settings);
        var package = await fixture.PackageAsync(3, ["North Branch", "South Branch", "East Branch"]);
        var (purchase, _) = await PurchaseAsync(package, "Month");
        await P0608Tests.DrainAsync(fixture);
        var manual = await fixture.PackageAsync(1, ["Manual Branch"]);
        var manualQuote = await AcceptAsync(manual, await FirstQuoteAsync(manual, "Month"));
        using var billing = await P0306Tests.SignInBillingAsync(fixture.Checkout);
        using (var receipt = await P0212Fixture.PostAsync(billing, P0306Tests.Path(manualQuote),
                   P0306Tests.Receipt(manualQuote, Instant.AddMinutes(-5))))
            Assert.Equal(HttpStatusCode.Created, receipt.StatusCode);
        var comp = await fixture.PackageAsync(1, ["Courtesy Branch"]);
        await GrantComplimentaryAsync(fixture, comp);

        // The facts the report reads: one provider capture for three shops, one manual receipt, one free grant.
        Assert.Equal(1L, await fixture.CountAsync("verified_payments"));
        Assert.Equal(1L, await fixture.CountAsync("manual_payment_receipts"));
        Assert.Equal(4L, await fixture.CountAsync("payment_fulfilment_shops"));
        Assert.Equal(1L, await fixture.CountAsync("complimentary_grants"));
        Assert.True(await fixture.CountAsync("payment_confirmations") >= 2);
        var provider = (long)(await fixture.ScalarAsync("SELECT amount_paise FROM verified_payments"))!;
        var received = (long)(await fixture.ScalarAsync("SELECT amount_paise FROM manual_payment_receipts"))!;

        var report = await ReadReportAsync(billing, Window(Instant.AddDays(-1), Instant.AddDays(1)));
        AssertContractShape(report);
        var summary = report.GetProperty("summary");
        Assert.Equal((provider + received).ToString(CultureInfo.InvariantCulture), Paise(summary, "verifiedGross"));
        Assert.Equal(2, summary.GetProperty("verifiedGross").GetProperty("count").GetInt32());
        Assert.Equal("0", Paise(summary, "confirmedRefunds"));
        Assert.Equal((provider + received).ToString(CultureInfo.InvariantCulture), Paise(summary, "netConfirmed"));
        AssertSettlementUnavailable(summary);
        var receipts = Items(report, "Receipt");
        Assert.Equal(2, receipts.Length);
        var gateway = Assert.Single(receipts, row => row.GetProperty("source").GetString() == "Provider");
        Assert.Equal(purchase.OrderId, gateway.GetProperty("orderId").GetGuid());
        Assert.Equal(3, gateway.GetProperty("shopCount").GetInt32());
        Assert.Equal("ProviderCapture", gateway.GetProperty("provenanceBasis").GetString());
        Assert.Equal(manualQuote.OrderId, Assert.Single(receipts, row => row.GetProperty("source").GetString() == "Manual")
            .GetProperty("orderId").GetGuid());
        Assert.DoesNotContain(report.GetProperty("items").EnumerateArray(), row => row.GetProperty("accountId").GetGuid() == comp.Account);

        var empty = await ReadReportAsync(billing, Window(Instant.AddDays(-30), Instant.AddDays(-20)));
        Assert.Equal("0", Paise(empty.GetProperty("summary"), "verifiedGross"));
        AssertSettlementUnavailable(empty.GetProperty("summary"));
        Assert.Empty(empty.GetProperty("items").EnumerateArray());
    }

    internal static string Window(DateTimeOffset from, DateTimeOffset to, string currency = "INR") =>
        $"{Route}?from={Uri.EscapeDataString(from.UtcDateTime.ToString("O", CultureInfo.InvariantCulture))}" +
        $"&to={Uri.EscapeDataString(to.UtcDateTime.ToString("O", CultureInfo.InvariantCulture))}&currency={currency}";

    internal static async Task<JsonElement> ReadReportAsync(P0110CookieBrowser admin, string path)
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

    /// <summary>A Licensing Manager grants one shop free access for a month: an access fact, never money.</summary>
    private static async Task GrantComplimentaryAsync(P0308Fixture fixture, Package package)
    {
        var catalogue = fixture.Checkout.Trial.Catalogue;
        using var owner = await catalogue.SignInOwnerAsync();
        const string email = "p0705.grants@example.test";
        var seed = await catalogue.EnrollOperatorAsync(owner, email);
        await P0206Fixture.GrantAsync(owner, email, "licensing-manager");
        using var manager = await catalogue.SignInOperatorAsync(seed, email);
        await P0701Tests.GrantComplimentaryAsync(manager, package.Account, package.Shops[0].ShopId, Instant.AddDays(1),
            Instant.AddDays(31));
    }
}
