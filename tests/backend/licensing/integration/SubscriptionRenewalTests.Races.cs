using System.Net;
using System.Text.Json;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class SubscriptionRenewalTests
{
    [Fact]
    public async Task CompetingAndReplayedRenewalPaymentsExtendThePaidTermOnce()
    {
        await using var fixture = await StartAsync(database, March31, ManualPaymentTests.Settings);
        var package = await fixture.PackageAsync(1);
        var (_, first) = await PurchaseAsync(package, "Month");
        fixture.At(Utc("2027-04-20T06:00:00Z"));
        var online = await AcceptAsync(package, await RenewalQuoteAsync(package, first, "Month"));
        var manual = await AcceptAsync(package, await RenewalQuoteAsync(package, first, "Month"));

        var attempt = await StartPaymentAsync(package, online);
        var second = await SimulatorPurchaseFixture.StartAsync(package.Payer.Client, manual, HttpStatusCode.Conflict);
        Assert.Equal(CheckoutPaymentsV1.AlreadyStarted, second.GetProperty("code").GetString());
        await SimulatorPurchaseFixture.CaptureAsync(package.Payer.Client, online, attempt);

        // Finance confirms the other order by bank transfer first; the captured online funds can no longer extend.
        using var billing = await SignInBillingAsync(fixture);
        var confirmed = await ConfirmManualAsync(billing, manual, Utc("2027-04-20T05:00:00Z"));
        Assert.Equal("Fulfilled", confirmed.GetProperty("fulfilment").GetString());
        var lost = await SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, online, attempt);
        SimulatorPurchaseFixture.AssertStatus(lost, "Verified", "NeedsReview", "NotApplicable");
        Assert.Equal(1L, await fixture.CountAsync("verified_payments", $"order_id = '{online.OrderId:D}'"));
        Assert.Equal(1L, await fixture.CountAsync("payment_fulfilments", $"predecessor_term_id = '{first:D}'"));
        using (var stale = await TryRenewalQuoteAsync(package, first, "Month"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        }

        // Funds awaiting finance review keep blocking a new online charge for the same shops.
        var renewed = (Guid)(await fixture.ScalarAsync(
            $"SELECT term_id FROM payment_fulfilments WHERE order_id = '{manual.OrderId:D}'"))!;
        var blocked = await AcceptAsync(package, await RenewalQuoteAsync(package, renewed, "Month"));
        Assert.Equal(CheckoutPaymentsV1.AlreadyStarted, (await SimulatorPurchaseFixture.StartAsync(package.Payer.Client, blocked,
            HttpStatusCode.Conflict)).GetProperty("code").GetString());
        Assert.Equal(2L, await fixture.CountAsync("payment_fulfilments", $"account_id = '{package.Account:D}'"));
        Assert.Equal(1L, await fixture.CountAsync("manual_payment_receipts"));
        Assert.Equal(May31, (await ShopTermAsync(package, package.Payer)).GetProperty("paidThrough").GetDateTimeOffset());
    }

    [Fact]
    public async Task ConcurrentVerificationOfOneRenewalOrderAppliesItOnce()
    {
        await using var fixture = await StartAsync(database, March31);
        var package = await fixture.PackageAsync(2);
        var (_, first) = await PurchaseAsync(package, "Month");
        fixture.At(Utc("2027-04-20T06:00:00Z"));
        var quote = await AcceptAsync(package, await RenewalQuoteAsync(package, first, "Month"));
        var attempt = await StartPaymentAsync(package, quote);
        await SimulatorPurchaseFixture.CaptureAsync(package.Payer.Client, quote, attempt);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, quote, attempt)));
        Assert.Single(results.Where(r => r.TryGetProperty("termId", out var term) && term.ValueKind == JsonValueKind.String)
            .Select(r => r.GetProperty("termId").GetGuid()).Distinct());
        SimulatorPurchaseFixture.AssertStatus(await SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, quote, attempt),
            "Verified", "Fulfilled", "Applying");
        Assert.Equal(1L, await fixture.CountAsync("payment_fulfilments", $"predecessor_term_id = '{first:D}'"));
        Assert.Equal(2L, await fixture.CountAsync("payment_fulfilments"));
        Assert.Equal(2L, await fixture.CountAsync("verified_payments"));
        Assert.Equal(4L, await fixture.CountAsync("payment_fulfilment_shops"));
        Assert.Equal(1L, await fixture.ScalarAsync(
            "SELECT count(*) FROM pg_constraint WHERE conname = 'payment_fulfilment_one_successor'"));
        Assert.Equal(May31, (await ShopTermAsync(package, package.Shops[1])).GetProperty("paidThrough").GetDateTimeOffset());
    }

    [Fact]
    public async Task DelayedManualReceiptIsJudgedByItsReceivedTimeAndAcceptedQuote()
    {
        await using var fixture = await StartAsync(database, March31, ManualPaymentTests.Settings);
        var package = await fixture.PackageAsync(1);
        var (_, first) = await PurchaseAsync(package, "Month");
        var receivedAt = April30.AddDays(1).AddHours(-2);
        fixture.At(receivedAt);
        var quote = await AcceptAsync(package, await RenewalQuoteAsync(package, first, "Month"));

        fixture.At(April30.AddDays(9));
        using var billing = await SignInBillingAsync(fixture);
        var confirmed = await ConfirmManualAsync(billing, quote, receivedAt);
        Assert.Equal("Fulfilled", confirmed.GetProperty("fulfilment").GetString());
        Assert.Equal($"{Iso(receivedAt)}|1|renewal/1|{first:D}", await ProvenanceAsync(fixture, quote));
        var status = await SimulatorPurchaseFixture.StatusAsync(package.Payer.Client, quote);
        Assert.Equal(April30, status.GetProperty("termStartsAt").GetDateTimeOffset());
        Assert.Equal(May31, status.GetProperty("termEndsAt").GetDateTimeOffset());
        Assert.Equal("Active", (await ShopTermAsync(package, package.Payer)).GetProperty("state").GetString());
    }

    private static async Task<SessionRefreshCookieBrowser> SignInBillingAsync(SubscriptionRenewalFixture fixture)
    {
        var seed = await ManualPaymentTests.EnrollBillingAsync(fixture.Checkout, ManualPaymentTests.BillingEmail);
        return await fixture.Checkout.Trial.Catalogue.SignInOperatorAsync(seed, ManualPaymentTests.BillingEmail);
    }

    internal static async Task<JsonElement> ConfirmManualAsync(SessionRefreshCookieBrowser billing, CheckoutQuoteV1 quote,
        DateTimeOffset receivedAt)
    {
        var command = new ConfirmManualPayment(Guid.NewGuid(), quote.Revision, quote.SnapshotHash, "fixture-bank", "fixture/1",
            $"BANK-{Guid.NewGuid():N}", "STATEMENT-LOCAL-TEST", receivedAt, quote.AmountPaise, quote.Currency,
            "Reconciled renewal against local fixture statement", true);
        using var preview = await ComplimentaryGrantFixture.PostAsync(billing, ManualPaymentTests.Path(quote) + "/preview", command);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        using var response = await ComplimentaryGrantFixture.PostAsync(billing, ManualPaymentTests.Path(quote), command);
        var body = await CatalogueAdminFixture.BodyAsync(response);
        Assert.True(response.StatusCode == HttpStatusCode.Created, body.GetRawText());
        return body;
    }
}
