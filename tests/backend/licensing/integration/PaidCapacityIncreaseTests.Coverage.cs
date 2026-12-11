using System.Net;
using System.Net.Http.Json;
using Intelibill.Domain.Enums;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class PaidCapacityIncreaseTests
{
    [Fact]
    public async Task CoverageFenceCountsPurchasedLinksAndPreservesNamedShopAuthority()
    {
        await using var fixture = await StartAsync(database, BillingAccountsFixture.WholeSecondNow());
        var package = await fixture.PackageAsync(3);
        var now = BillingAccountsFixture.WholeSecondNow().AddSeconds(1);
        fixture.At(now);
        await BillingAccountsFixture.SetSignInClockAsync(fixture.Hosts.Fixture.Clock, now);
        var (purchase, term) = await PurchaseAsync(package, "Month");
        var order = await IncreaseSeatsAsync(fixture, package, term, purchase.PreviewEndsAt);
        var delivery = fixture.Checkout.Delivery;
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        Assert.False(await SlotAvailableAsync(fixture, package, term)); // All three P03 links occupy slots.
        await PayAsync(package, order);
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        Assert.False(await SlotAvailableAsync(fixture, package, term)); // Reservation grants no fourth slot.
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);
        Assert.True(await SlotAvailableAsync(fixture, package, term));
        Assert.Equal(4, (await AccountTermAsync(package, term)).GetProperty("purchasedCapacity").GetInt32());

        // P03's named-shop guard still applies. Assigning the fourth slot requires SlotAssignment.
        var stranger = await AccessStatusFixture.SignInAsync(fixture.Hosts, ShopRole.Owner);
        using var refused = await package.Payer.Client.PostAsJsonAsync($"/api/billing/accounts/{package.Account}/affiliations", new
        {
            operationKey = Guid.NewGuid(),
            shopId = stranger.ShopId,
            withoutCoverage = false,
            termId = term,
        });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("Billing.AffiliationConflict", await CatalogueAdminFixture.CodeAsync(refused));
        Assert.Equal(3L, await fixture.CountAsync("payment_fulfilment_shops", $"term_id='{term}'"));
        Assert.Equal(0L, await fixture.CountAsync("shop_affiliations", $"term_id='{term}'"));
        Assert.Equal(
            1L,
            await delivery.MerchantScalarAsync($"SELECT count(*) FROM shop_memberships WHERE user_id='{package.Payer.UserId}'"));
    }

    /// <summary>A complimentary term covers only the shops its grant names; the payer cannot select it for another.</summary>
    [Fact]
    public async Task ComplimentaryTermBelongsToItsNamedShops()
    {
        var now = BillingAccountsFixture.WholeSecondNow().AddSeconds(1);
        await using var fixture = await StartAsync(database, now);
        fixture.At(now);
        await BillingAccountsFixture.SetSignInClockAsync(fixture.Hosts.Fixture.Clock, now);
        var package = await fixture.PackageAsync(2);
        var grant = await ComplimentaryGrantFixture.GrantAsync(fixture.Checkout.Trial.CatalogueManager!, package.Account,
            ComplimentaryGrantFixture.Draft([package.Shops[0].ShopId], now, now.AddDays(10)));
        var term = grant.GetProperty("termId").GetGuid();

        using var refused = await package.Payer.Client.PostAsJsonAsync($"/api/billing/accounts/{package.Account}/affiliations", new
        {
            operationKey = Guid.NewGuid(),
            shopId = package.Shops[1].ShopId,
            withoutCoverage = false,
            termId = term,
        });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("Billing.AffiliationConflict", await CatalogueAdminFixture.CodeAsync(refused));
        Assert.Equal(0L, await fixture.CountAsync("shop_affiliation_requests", $"term_id='{term}'"));
    }

    private static async Task<bool> SlotAvailableAsync(SubscriptionRenewalFixture fixture, Package package, Guid term) =>
        (bool)(await fixture.ScalarAsync($"SELECT public.capacity_slot_available('{package.Account}','{term}',3)"))!;
}
