using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class PaidCapacityIncreaseTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProviderSeesFinalManualDecision(bool expire)
    {
        await using var fixture = await StartAsync(database, January31, ManualPaymentTests.Settings);
        var (package, _, path, request) = await PreviewAsync(fixture);
        var order = await ConvertAsync(package, path, request);
        var delivery = fixture.Checkout.Delivery;
        await delivery.ScanAsync(true);
        await ExchangeAsync(delivery);
        using var finance = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        var receipts = ManualPaymentTests.Path(order);
        using var created = await ComplimentaryGrantFixture.PostAsync(finance, receipts, ManualPaymentTests.Receipt(order, February14));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var receipt = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("receiptId").GetGuid();
        await ExchangeAsync(delivery);
        if (expire)
        {
            fixture.At(February14.AddMinutes(5));
        }

        await delivery.DrainAsync(true);
        await delivery.DeliverAsync(false);
        using var read = await finance.SendAsync(HttpMethod.Get, receipts);
        read.EnsureSuccessStatusCode();
        var view = await read.Content.ReadFromJsonAsync<JsonElement>();
        var saved = Assert.Single(view.GetProperty("receipts").EnumerateArray());
        Assert.Equal(expire ? "NeedsReview" : "Fulfilled", saved.GetProperty("fulfilment").GetString());
        using var reviews = await finance.SendAsync(HttpMethod.Get, $"/api/admin/accounts/{package.Account}/payment-reviews");
        reviews.EnsureSuccessStatusCode();
        var cases = (await reviews.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToArray();
        if (!expire)
        { Assert.Empty(cases); return; }
        var item = Assert.Single(cases);
        Assert.Equal(order.OrderId, item.GetProperty("orderId").GetGuid());
        Assert.Equal(receipt, item.GetProperty("manualReceiptId").GetGuid());
        Assert.Equal("ReservationExpired", item.GetProperty("classification").GetString());
    }

    [Fact]
    public async Task SecondIncreaseUsesAppliedPriceAndSeatsOnOriginalTerm()
    {
        await using var fixture = await StartAsync(database, BillingAccountsFixture.WholeSecondNow());
        var package = await fixture.PackageAsync(2);
        var now = BillingAccountsFixture.WholeSecondNow().AddSeconds(1);
        fixture.At(now);
        await BillingAccountsFixture.SetSignInClockAsync(fixture.Hosts.Fixture.Clock, now);
        var (purchase, term) = await PurchaseAsync(package, "Month");
        var delivery = fixture.Checkout.Delivery;
        var first = await IncreaseSeatsAsync(fixture, package, term, purchase.PreviewEndsAt);
        await ExchangeAsync(delivery);
        await PayAsync(package, first);
        await ExchangeAsync(delivery);
        await ExchangeAsync(delivery);
        await ExchangeAsync(delivery);
        var plan = (Guid)(await fixture.ScalarAsync($"SELECT plan_id FROM plan_versions WHERE id='{package.Plan}'"))!;
        var next = await CheckoutQuoteTests.PublishPlanAsync(fixture.Checkout.Trial, plan, first.PlanVersionId, 7, 24000);
        using var preview = await PostQuoteAsync(package, term, Request(next, 5, 4, purchase.PreviewEndsAt));
        preview.EnsureSuccessStatusCode();
        var quote = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(4, quote.GetProperty("priorCapacity").GetInt32());
        Assert.Equal(6, quote.GetProperty("priorMemberAllowance").GetInt32());
        Assert.Equal(33000, quote.GetProperty("purchasedGrossPaise").GetInt64());
        var order = await ConvertAsync(package, $"{QuotesPath(package.Account, term)}/{quote.GetProperty("quoteId").GetGuid()}/order",
            new { operationKey = Guid.NewGuid(), snapshotHash = quote.GetProperty("snapshotHash").GetString() });
        await PayAsync(package, order);
        await ExchangeAsync(delivery);
        await ExchangeAsync(delivery);
        Assert.Equal(
            1L,
            await fixture.CountAsync("capacity_increases", $"order_id='{order.OrderId}' AND state='Applied' AND target_revision=2"));
        var visible = await AccountTermAsync(package, term);
        Assert.Equal(purchase.PreviewEndsAt, visible.GetProperty("paidThrough").GetDateTimeOffset());
        Assert.Equal(5, visible.GetProperty("purchasedCapacity").GetInt32());
        Assert.Equal(7, visible.GetProperty("memberAllowance").GetInt32());
        var shop = package.Shops[1];
        var staff = await StaffAsync(fixture, shop.ShopId, 5);
        var activatedAt = Intelibill.Shared.Contracts.V1.EntitlementSnapshotsV1.Instant(delivery.AuthClock);
        await LicensingPostgreSqlFixture.ExecuteAsync(delivery.MerchantDb,
            $"UPDATE shop_license_states SET enforcement_activated_at='{activatedAt:O}'::timestamptz WHERE shop_id='{shop.ShopId}'");
        using var finalSeat = await ActivateAsync(shop, staff[0]);
        finalSeat.EnsureSuccessStatusCode();
        using var excess = await ActivateAsync(shop, staff[1]);
        Assert.Equal("Licence.MemberCapacityReached", await CatalogueAdminFixture.CodeAsync(excess));
    }
}
