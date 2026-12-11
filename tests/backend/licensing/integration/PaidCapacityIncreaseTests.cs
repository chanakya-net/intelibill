using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class PaidCapacityIncreaseTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task PayableQuoteCreatesOneBoundOrder()
    {
        await using var fixture = await StartAsync(database, January31);
        var (package, term, path, request) = await PreviewAsync(fixture);
        using var converted = await package.Payer.Client.PostAsJsonAsync(path, request);
        Assert.True(converted.IsSuccessStatusCode, $"Convert reviewed quote returned {(int)converted.StatusCode}");
        var order = await converted.Content.ReadFromJsonAsync<CheckoutQuoteV1>();
        Assert.Equal(term, order!.TermId);
        Assert.Equal(10862L, order.AmountPaise);
        Assert.Equal(February29, order.PreviewEndsAt);
        Assert.Equal(February14.AddMinutes(15), order.ExpiresAt);
        using var replay = await package.Payer.Client.PostAsJsonAsync(path, request);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(order.OrderId, (await replay.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!.OrderId);
        Assert.Equal(2L, await fixture.CountAsync("checkout_orders"));
        Assert.Equal(1L, await fixture.CountAsync("verified_payments"));
    }

    [Fact]
    public async Task FullPaymentQueuesOneIncreaseWithoutCreatingATerm()
    {
        await using var fixture = await StartAsync(database, January31);
        var (package, term, path, request) = await PreviewAsync(fixture);
        using var converted = await package.Payer.Client.PostAsJsonAsync(path, request);
        converted.EnsureSuccessStatusCode();
        var order = await AcceptAsync(package, (await converted.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!);
        var attempt = await StartPaymentAsync(package, order);
        var accepted = await SimulatorPurchaseFixture.StatusAsync(package.Payer.Client, order);
        Assert.Equal("AwaitingPayment", accepted.GetProperty("payment").GetString());
        Assert.Equal(0L, await fixture.CountAsync("verified_payments", $"order_id = '{order.OrderId:D}'"));
        await SimulatorPurchaseFixture.CaptureAsync(package.Payer.Client, order, attempt);
        var paid = await SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, order, attempt);
        SimulatorPurchaseFixture.AssertStatus(paid, "Verified", "Pending", "NotApplicable");
        await SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, order, attempt);
        Assert.Equal(1L, await fixture.CountAsync("verified_payments", $"order_id = '{order.OrderId:D}'"));
        Assert.Equal(1L, await fixture.CountAsync("payment_confirmations", $"order_id = '{order.OrderId:D}'"));
        Assert.Equal(1L, await fixture.CountAsync("entitlement_messages", "kind = 'CapacityReserve'"));
        Assert.Equal(1L, await fixture.CountAsync("subscription_coverage_terms"));
        Assert.Equal(February29, (await AccountTermAsync(package, term)).GetProperty("paidThrough").GetDateTimeOffset());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReservationDecisionSurvivesReplayAndKeepsOriginalAnchor(bool expireAtBoundary)
    {
        await using var fixture = await StartAsync(database, January31);
        var (package, term, path, request) = await PreviewAsync(fixture);
        using var converted = await package.Payer.Client.PostAsJsonAsync(path, request);
        converted.EnsureSuccessStatusCode();
        var order = await AcceptAsync(package, (await converted.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!);
        var delivery = fixture.Checkout.Delivery;
        await delivery.ScanAsync(true);
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        var original = await SubscriptionRenewalTests.TermRowAsync(fixture, term);
        await PayAsync(package, order);
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        Assert.Equal(1L, await fixture.CountAsync("entitlement_messages", "kind = 'CapacityConsume'"));
        if (expireAtBoundary)
        {
            fixture.At(February14.AddMinutes(5));
        }

        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        var paid = await SimulatorPurchaseFixture.StatusAsync(package.Payer.Client, order);
        SimulatorPurchaseFixture.AssertStatus(paid, "Verified", expireAtBoundary ? "NeedsReview" : "Fulfilled",
            expireAtBoundary ? "NotApplicable" : "Applied");
        Assert.False(paid.GetProperty("canStart").GetBoolean());
        var status = await AccountTermAsync(package, term);
        Assert.Equal(expireAtBoundary ? 3 : 4, status.GetProperty("purchasedCapacity").GetInt32());
        Assert.Equal(February29, status.GetProperty("paidThrough").GetDateTimeOffset());
        Assert.Equal(original, await SubscriptionRenewalTests.TermRowAsync(fixture, term));
        Assert.Equal(1L, await fixture.CountAsync("payment_confirmations", $"order_id='{order.OrderId:D}'"));
        if (expireAtBoundary)
        {
            await AssertOnlineReviewReplayAsync(fixture, order);
        }
    }

    private static async Task AssertOnlineReviewReplayAsync(SubscriptionRenewalFixture fixture, CheckoutQuoteV1 order)
    {
        var delivery = fixture.Checkout.Delivery;
        var eventId = await fixture.ScalarAsync($"SELECT consume_event FROM capacity_increases WHERE order_id='{order.OrderId}'");
        var bytes = (byte[])(await delivery.MerchantScalarAsync($"SELECT payload FROM entitlement_messages WHERE event_id='{eventId}'"))!;
        using var signed = await delivery.Transport.SignedAsync(
            bytes,
            delivery.AuthClock,
            merchant: true,
            path: CapacityReservationV1.ReceiptPath);
        using var replay = await delivery.LicensingApi.SendAsync(signed);
        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        var orderFilter = $"order_id='{order.OrderId}'";
        Assert.Equal(1L, await fixture.CountAsync("payment_events", $"{orderFilter} AND kind='PaidNeedsReview'"));
        using var finance = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        using var reviews = await finance.SendAsync(HttpMethod.Get, $"/api/admin/accounts/{order.AccountId}/payment-reviews");
        reviews.EnsureSuccessStatusCode();
        var item = Assert.Single((await reviews.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.Equal("ReservationExpired", item.GetProperty("classification").GetString());
        Assert.Equal(order.OrderId, item.GetProperty("orderId").GetGuid());
        Assert.Equal(await fixture.ScalarAsync($"SELECT attempt_id FROM verified_payments WHERE {orderFilter}"),
            item.GetProperty("attemptId").GetGuid());
    }

    private static async Task<(Package Package, Guid Term, string Path, object Request)> PreviewAsync(SubscriptionRenewalFixture fixture)
    {
        var package = await fixture.PackageAsync(2, ShopNames);
        var (_, term) = await PurchaseAsync(package, "Month");
        var successor = await RepriceAsync(fixture, package, 18000);
        fixture.At(February14);
        using var quoted = await PostQuoteAsync(package, term, Request(successor, 4, 3, February29));
        quoted.EnsureSuccessStatusCode();
        var quote = await quoted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Payable", quote.GetProperty("outcome").GetString());
        var path = $"{QuotesPath(package.Account, term)}/{quote.GetProperty("quoteId").GetGuid():D}/order";
        var request = new { operationKey = Guid.NewGuid(), snapshotHash = quote.GetProperty("snapshotHash").GetString() };
        return (package, term, path, request);
    }
}
