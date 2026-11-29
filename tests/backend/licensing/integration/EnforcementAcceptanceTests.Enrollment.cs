using System.Net;
using System.Net.Http.Json;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class EnforcementAcceptanceTests
{
    [Fact]
    public async Task Delivery_keeps_production_observe_only()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database,
            businessClock: new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() });
        const string activeCount = "SELECT count(*) FROM shop_license_states WHERE enforcement_activated_at IS NOT NULL";
        var priorActivations = (long)(await fixture.MerchantScalarAsync(activeCount))!;
        var (shop, account) = await PrepareShopAsync(fixture, enroll: false);
        using var client = shop.Client;
        var (service, _) = await AddServiceAsync(shop);
        using var admin = await RestrictionPropagationTests.SignInSecurityAsync(fixture);
        var path = $"/api/admin/accounts/{account:D}/restrictions";
        var id = await RestrictionReleaseTests.SuspendAsync(admin, path, "Shop", shop.ShopId, "Trading");
        await DrainAsync(fixture);
        await RestrictionPropagationTests.AssertPropagationAsync(admin, path, id, "Acknowledged");

        using var observe = await client.GetAsync(AuthorityPath(shop.ShopId));
        var decision = await ReadAsync(observe, HttpStatusCode.Forbidden);
        Assert.Equal("Licence.TradingRestricted", decision.GetProperty("code").GetString());
        Assert.False(decision.GetProperty("enforced").GetBoolean());
        using var allowed = await client.PostAsJsonAsync("/api/sales", SaleRequest(service, "enforcement-acceptance-observe"));
        Assert.True(allowed.StatusCode == HttpStatusCode.Created, await allowed.Content.ReadAsStringAsync());

        // Delivering and releasing a restriction never activates enforcement; only enrollment does.
        await ReleaseAsync(admin, path, id);
        await DrainAsync(fixture);
        Assert.Equal(priorActivations, await fixture.MerchantScalarAsync(activeCount));

        await RestrictionPropagationTests.EnrollAsync(fixture, shop);
        Assert.Equal(priorActivations + 1, await fixture.MerchantScalarAsync(activeCount));
    }
}
