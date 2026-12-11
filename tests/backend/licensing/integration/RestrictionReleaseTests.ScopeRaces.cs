using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class RestrictionReleaseTests
{
    [Theory]
    [InlineData("Account")]
    [InlineData("Shop")]
    public async Task SuspensionsRacingForOneScopeWaitOnTheAccountAndSaveOneVersion(string scope)
    {
        await using var fixture = await StartAsync();
        var shop = await CreateTradingShopAsync(fixture.Hosts);
        var account = await LinkAsync(fixture, shop);
        var (alpha, beta) = await TwoSecurityAdminsAsync(fixture);
        using var sessions = new RefundApprovalTests.Disposables(alpha, beta);
        var path = $"/api/admin/accounts/{account:D}/restrictions";
        Guid? shopId = scope == "Shop" ? shop.ShopId : null;

        // Both administrators preview version 0 of the same scope before either saves.
        var first = await SuspensionCommandAsync(alpha, path, scope, shopId, "Security");
        var second = await SuspensionCommandAsync(beta, path, scope, shopId, "Trading");

        Task<HttpResponseMessage> one, two;
        await using (var fence = await BillingAccountFence.HoldAsync(fixture.Hosts, account))
        {
            one = ComplimentaryGrantFixture.PostAsync(alpha, path, first);
            two = ComplimentaryGrantFixture.PostAsync(beta, path, second);
            Assert.Equal(2L, await fence.WaitForBlockedAsync(2));
            Assert.Equal(0L, await fixture.Trial.CountAsync("operational_restrictions"));
        }

        using var a = await one;
        using var b = await two;
        await AssertOneWinnerAsync(a, b, "Suspension.VersionConflict");
        Assert.Equal(1L, await fixture.Trial.CountAsync("operational_restrictions"));
        Assert.Equal(1L, await fixture.Trial.CountAsync("operational_restriction_deliveries"));
        Assert.Equal(1L, await fixture.SourceScalarAsync($"""
            SELECT count(*) FROM operational_restrictions
            WHERE account_id = '{account:D}' AND shop_id IS NOT DISTINCT FROM {Sql(shopId)} AND version = 1
            """));
    }

    [Fact]
    public async Task ReleasesRacingForOneSuspensionWaitOnTheAccountAndRecordOneRelease()
    {
        await using var fixture = await StartAsync();
        var shop = await CreateTradingShopAsync(fixture.Hosts);
        var account = await LinkAsync(fixture, shop);
        var (alpha, beta) = await TwoSecurityAdminsAsync(fixture);
        using var sessions = new RefundApprovalTests.Disposables(alpha, beta);
        var path = $"/api/admin/accounts/{account:D}/restrictions";
        var id = await SuspendAsync(alpha, path, "Account", null);
        var releasePath = $"{path}/{id:D}/release";

        // Both administrators preview the same active suspension before either releases it.
        var first = await PreviewReleaseAsync(alpha, releasePath);
        var second = await PreviewReleaseAsync(beta, releasePath);

        Task<HttpResponseMessage> one, two;
        await using (var fence = await BillingAccountFence.HoldAsync(fixture.Hosts, account))
        {
            one = ComplimentaryGrantFixture.PostAsync(alpha, releasePath, first);
            two = ComplimentaryGrantFixture.PostAsync(beta, releasePath, second);
            Assert.Equal(2L, await fence.WaitForBlockedAsync(2));
            Assert.Equal(0L, await fixture.Trial.CountAsync("operational_restriction_releases"));
        }

        using var a = await one;
        using var b = await two;
        await AssertOneWinnerAsync(a, b, "Suspension.VersionConflict");
        Assert.Equal(1L, await fixture.Trial.CountAsync("operational_restriction_releases"));
        Assert.Equal(1L, await fixture.Trial.CountAsync("operational_restriction_release_deliveries"));
        // The release takes the next version and names the account head it superseded.
        Assert.Equal(1L, await fixture.SourceScalarAsync($"""
            SELECT count(*) FROM operational_restriction_releases l
            JOIN entitlement_account_heads h ON h.account_id = l.account_id
            WHERE l.restriction_id = '{id:D}' AND l.version = 2 AND h.released_revision = l.prior_revision
            """));
    }

    private static async Task<(SessionRefreshCookieBrowser Alpha, SessionRefreshCookieBrowser Beta)> TwoSecurityAdminsAsync(
        EntitlementDeliveryFixture fixture)
    {
        using var owner = await fixture.Trial.Catalogue.SignInOwnerAsync();
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var alpha = await SignInOperatorAsync(fixture, owner, "race.alpha@example.test", ["security-administrator"]);
#pragma warning restore CA2000
        var beta = await SignInOperatorAsync(fixture, owner, "race.beta@example.test", ["security-administrator"]);
        return (alpha, beta);
    }

    private static async Task<object> SuspensionCommandAsync(SessionRefreshCookieBrowser admin, string path, string scope,
        Guid? shopId, string mode)
    {
        using var preview = await ComplimentaryGrantFixture.PostAsync(admin, path + "/preview", new { scope, shopId });
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var impact = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0L, impact.GetProperty("version").GetInt64());
        return new
        {
            scope,
            shopId,
            mode,
            expectedVersion = 0L,
            impactDigest = impact.GetProperty("impactDigest").GetString(),
            operationKey = Guid.NewGuid(),
            customerExplanation = "Contact support about shop access.",
            internalReason = "Concurrent review.",
            reviewReference = "CASE-RACE"
        };
    }

    private static async Task AssertOneWinnerAsync(HttpResponseMessage a, HttpResponseMessage b, string loserCode)
    {
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict],
            new[] { a.StatusCode, b.StatusCode }.Order().ToArray());
        var loser = a.StatusCode == HttpStatusCode.Conflict ? a : b;
        Assert.Equal(loserCode, await CatalogueAdminFixture.CodeAsync(loser));
    }

    private static string Sql(Guid? value) => value is { } id ? $"'{id:D}'::uuid" : "NULL::uuid";
}
