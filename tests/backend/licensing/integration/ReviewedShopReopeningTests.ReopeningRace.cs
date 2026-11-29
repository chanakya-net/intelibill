using System.Net;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ReviewedShopReopeningTests
{
    [Fact]
    public async Task ReopeningsRacingForOneClosureWaitOnTheAccountAndReopenItOnce()
    {
        var clock = new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() };
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, businessClock: clock);
        var (owner, account, route) = await CloseAsync(fixture, clock.Now);
        AlignProviderClock(fixture);
        using var platform = await fixture.Trial.Catalogue.SignInOwnerAsync();
        using var alpha = await SignInAsync(fixture, ownerSession: platform, operatorEmail: "reopening-alpha@example.test");
        using var beta = await SignInAsync(fixture, ownerSession: platform, operatorEmail: "reopening-beta@example.test");

        // Both managers review the same closure version, each with its own owner consent reference.
        var first = Command(await PreviewAsync(alpha, route), owner);
        var second = Command(await PreviewAsync(beta, route), owner) with { OwnerConsentReference = "REVIEW-898-002" };

        Task<HttpResponseMessage> one, two;
        await using (var fence = await BillingAccountFence.HoldAsync(fixture.Hosts, account))
        {
            one = ComplimentaryGrantFixture.PostAsync(alpha, route, first);
            two = ComplimentaryGrantFixture.PostAsync(beta, route, second);
            Assert.Equal(2L, await fence.WaitForBlockedAsync(2));
            Assert.Equal(0L, await fixture.Trial.CountAsync("operational_closure_reopenings"));
        }

        using var a = await one;
        using var b = await two;
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], new[] { a.StatusCode, b.StatusCode }.Order().ToArray());
        var loser = a.StatusCode == HttpStatusCode.Conflict ? a : b;
        Assert.Equal("Reopening.AlreadyReopened", await CatalogueAdminFixture.CodeAsync(loser));

        // One reopening takes the next closure version, opens the shop and names the head it superseded.
        Assert.Equal(1L, await fixture.Trial.CountAsync("operational_closure_reopenings"));
        Assert.Equal(1L, await fixture.SourceScalarAsync($"""
            SELECT count(*) FROM operational_closure_reopenings r
            JOIN entitlement_snapshots s ON s.event_id = r.event_id
            WHERE r.account_id = '{account:D}' AND r.shop_id = '{owner.ShopId:D}'
                AND r.version = 2 AND r.opens_shop AND s.shop_revision = r.prior_revision + 1
            """));
        Assert.Equal("Active", (await fixture.LatestSnapshotAsync(owner.ShopId)).Shop?.State);
    }
}
