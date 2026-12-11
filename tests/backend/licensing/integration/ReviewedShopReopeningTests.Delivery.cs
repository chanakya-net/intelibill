using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ReviewedShopReopeningTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task MerchantAppliesOnlyAnExplicitReopeningAndAcknowledgesIt(bool reordered, bool activated)
    {
        var clock = new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() };
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, businessClock: clock);
        var (owner, account, route) = await CloseAsync(fixture, clock.Now, till: true);
        var closed = await fixture.LatestSnapshotAsync(owner.ShopId);
        await fixture.DrainAsync(source: false);
        if (activated)
        {
            await ActivateAsync(fixture, owner);
        }

        if (!reordered)
        {
            await fixture.DrainAsync(source: true);
            await AssertUnprovedReopeningRejectedAsync(fixture, closed);
            if (activated)
            {
                await AssertTradingHeldAsync(owner);
            }
        }
        using var admin = await SignInAsync(fixture);
        var impact = await PreviewAsync(admin, route);
        using var reopened = await ComplimentaryGrantFixture.PostAsync(admin, route, await CommandAsync(impact, owner));
        Assert.True(reopened.StatusCode == HttpStatusCode.Created, await reopened.Content.ReadAsStringAsync());
        await AssertPropagationAsync(admin, account, "Pending");
        await AssertMerchantStatusAsync(owner, received: false, activated ? false : null);

        if (reordered)
        {
            var (http, receipt) = await fixture.SendAsync(await fixture.LatestSnapshotAsync(owner.ShopId));
            http.Dispose();
            Assert.Equal("Applied", receipt?.Disposition);
            var (oldHttp, oldReceipt) = await fixture.SendAsync(closed);
            oldHttp.Dispose();
            Assert.Equal("Superseded", oldReceipt?.Disposition);
        }
        await fixture.DrainAsync(source: true);
        var snapshot = await fixture.LatestSnapshotAsync(owner.ShopId);
        var projection = await fixture.MerchantScalarAsync($"""
            SELECT concat_ws('|', state, revision, reopened_revision) FROM shop_license_states WHERE shop_id = '{owner.ShopId:D}'
            """);
        var delivery = await fixture.SourceScalarAsync($"""
            SELECT concat_ws('|', status, last_failure) FROM entitlement_outbox WHERE event_id = '{snapshot.EventId:D}'
            """);
        Assert.True(Equals($"Active|{snapshot.Shop!.Revision}|{snapshot.Shop.ReopenedRevision}", projection),
            $"Expected current reopening projection; observed {projection}; provider delivery {delivery}.");
        await AssertMerchantStatusAsync(owner, received: true, activated ? true : null);
        await AssertPropagationAsync(admin, account, "Pending");
        await fixture.DrainAsync(source: false);
        await AssertPropagationAsync(admin, account, "Acknowledged");
        if (activated)
        {
            using var till = await RestrictionPropagationTests.WriteTillAsync(owner, "reopened-till", "Reopened till");
            Assert.True(till.IsSuccessStatusCode, await till.Content.ReadAsStringAsync());
        }
    }

    private static async Task AssertUnprovedReopeningRejectedAsync(EntitlementDeliveryFixture fixture,
        Intelibill.Shared.Contracts.V1.EntitlementSnapshotV1 closed)
    {
        foreach (var cutoff in new long?[] { null, closed.Shop!.Revision - 1 })
        {
            var forged = closed with
            {
                EventId = Guid.NewGuid(),
                Shop = closed.Shop with
                {
                    Revision = closed.Shop.Revision + 1,
                    State = "Active",
                    ReopenedRevision = cutoff,
                }
            };
            var (http, receipt) = await fixture.SendAsync(forged);
            http.Dispose();
            Assert.Equal("ConflictingShopScope", receipt?.Disposition);
        }
    }

    private static async Task ActivateAsync(EntitlementDeliveryFixture fixture, Merchant owner)
    {
        var activatedAt = Intelibill.Shared.Contracts.V1.EntitlementSnapshotsV1.Instant(fixture.AuthClock);
        await fixture.MerchantScalarAsync($"""
            UPDATE shop_license_states SET enforcement_activated_at = '{activatedAt:O}'::timestamptz
            WHERE shop_id = '{owner.ShopId:D}' RETURNING shop_id
            """);
    }

    private static async Task AssertTradingHeldAsync(Merchant owner)
    {
        using var denied = await RestrictionPropagationTests.WriteTillAsync(owner, "closed-till", "Still closed");
        Assert.Equal("Licence.TradingRestricted", await CatalogueAdminFixture.CodeAsync(denied));
    }

    private static async Task AssertMerchantStatusAsync(Merchant owner, bool received, bool? enforced, bool partial = false)
    {
        using var response = await owner.Client.GetAsync($"/api/licensing/shops/{owner.ShopId:D}/status");
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var status = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.String, status.GetProperty("reopenedAt").ValueKind);
        Assert.Equal(received, status.GetProperty("reopeningReceived").GetBoolean());
        Assert.Equal(enforced, status.TryGetProperty("reopeningEnforced", out var local) ? local.GetBoolean() : null);
        Assert.Equal(partial, status.TryGetProperty("closedAt", out _));
#pragma warning disable IDE0075 // Keep the existing assertion and its truth table.
        Assert.Equal(partial || enforced.HasValue ? false : true, status.GetProperty("observeOnly").GetBoolean());
#pragma warning restore IDE0075
        Assert.Equal(received && !partial, status.TryGetProperty("reopenedVersion", out _));
        Assert.False(status.TryGetProperty("reopeningRequiredRevision", out _));
        if (partial)
        {
            Assert.True(status.GetProperty("closureEnforced").GetBoolean());
        }
    }

    private static async Task AssertPropagationAsync(SessionRefreshCookieBrowser admin, Guid account, string expected)
    {
        using var response = await admin.SendAsync(HttpMethod.Get, $"/api/admin/accounts/{account:D}/closures");
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var closure = Assert.Single((await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        var shop = Assert.Single(closure.GetProperty("shops").EnumerateArray());
        Assert.Equal(expected, shop.GetProperty("reopening").GetProperty("propagation").GetString());
    }
}
