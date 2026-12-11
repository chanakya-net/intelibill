using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class RestrictionReleaseTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task ReleaseSpecificSuspensionRecordsImmutableEvidence()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database,
            businessClock: new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() });
        var shop = await CreateTradingShopAsync(fixture.Hosts);
        var account = await LinkAsync(fixture, shop);
        using var admin = await SignInSecurityAsync(fixture);
        var path = $"/api/admin/accounts/{account:D}/restrictions";
        var id = await SuspendAsync(admin, path, "Account", null);

        var releasePath = $"{path}/{id:D}/release";
        var command = await PreviewReleaseAsync(admin, releasePath);
        using var saved = await ComplimentaryGrantFixture.PostAsync(admin, releasePath, command);
        Assert.True(saved.StatusCode == HttpStatusCode.Created, await saved.Content.ReadAsStringAsync());
        using var repeated = await ComplimentaryGrantFixture.PostAsync(admin, releasePath, command);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(1L, await fixture.Trial.CountAsync("operational_restrictions"));
        Assert.Equal(1L, await fixture.Trial.CountAsync("operational_restriction_releases"));
        var release = (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("release");
        var replay = (await repeated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("release");
        Assert.Equal(release.GetProperty("id").GetGuid(), replay.GetProperty("id").GetGuid());
        Assert.Equal(2, release.GetProperty("version").GetInt64());
        Assert.NotEqual(Guid.Empty, release.GetProperty("releasedBy").GetGuid());
        Assert.Equal(fixture.Hosts.StatusClock.Now, release.GetProperty("releasedAt").GetDateTimeOffset());
        Assert.Equal(command.Reason, await fixture.SourceScalarAsync(
            $"SELECT reason FROM operational_restriction_releases WHERE restriction_id = '{id:D}'"));
        using var csrf = await admin.SendAsync(HttpMethod.Post, releasePath, command);
        Assert.Equal(HttpStatusCode.Forbidden, csrf.StatusCode);
        using var invalid = await ComplimentaryGrantFixture.PostAsync(admin, releasePath, command with { Reason = "  " });
        Assert.Equal("Suspension.InvalidRelease", await CatalogueAdminFixture.CodeAsync(invalid));
        using var foreign = await ComplimentaryGrantFixture.PostAsync(admin, $"{path}/{Guid.NewGuid():D}/release", command);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        fixture.Trial.Catalogue.Clock.Advance(TimeSpan.FromMinutes(5));
        using var stale = await ComplimentaryGrantFixture.PostAsync(admin, releasePath, command);
        Assert.Equal("Suspension.RecentMfaRequired", await CatalogueAdminFixture.CodeAsync(stale));
    }

    [Fact]
    public async Task ReleaseRoutesRequireSecurityAuthorityAccountScopeAndMatchingSession()
    {
        await using var fixture = await StartAsync();
        var shop = await CreateTradingShopAsync(fixture.Hosts);
        var otherShop = await CreateTradingShopAsync(fixture.Hosts);
        var account = await LinkAsync(fixture, shop);
        var otherAccount = await LinkAsync(fixture, otherShop);
        var catalogue = fixture.Trial.Catalogue;
        using var owner = await catalogue.SignInOwnerAsync();
        using var security = await SignInOperatorAsync(fixture, owner, "release.security@example.test", ["security-administrator"]);
        using var support = await SignInOperatorAsync(fixture, owner, "release.support@example.test", ["support"]);
        var path = $"/api/admin/accounts/{account:D}/restrictions";
        var id = await SuspendAsync(security, path, "Account", null);
        var releasePath = $"{path}/{id:D}/release";
        var command = await PreviewReleaseAsync(security, releasePath);

        await AssertReleaseRoutesDeniedAsync(fixture, support, releasePath, command,
            HttpStatusCode.Forbidden, "Suspension.AccessDenied");
        await AssertReleaseRoutesDeniedAsync(fixture, security,
            $"/api/admin/accounts/{otherAccount:D}/restrictions/{id:D}/release", command,
            HttpStatusCode.NotFound, "Suspension.NotFound");

        var client = catalogue.Api.CreateClient();
        client.DefaultRequestHeaders.Add("X-Admin-Session", Guid.NewGuid().ToString("D"));
        using var mismatched = security.Fork(client);
        await AssertReleaseRoutesDeniedAsync(fixture, mismatched, releasePath, command,
            HttpStatusCode.Unauthorized, "Admin.SessionEnded");
    }

    private static async Task AssertReleaseRoutesDeniedAsync(
        EntitlementDeliveryFixture fixture,
        SessionRefreshCookieBrowser admin,
        string path,
        ReleaseRequest command, HttpStatusCode status, string code)
    {
        using var preview = await ComplimentaryGrantFixture.PostAsync(admin, path + "/preview", new { });
        Assert.Equal(status, preview.StatusCode);
        Assert.Equal(code, await CatalogueAdminFixture.CodeAsync(preview));
        Assert.Equal(0L, await fixture.Trial.CountAsync("operational_restriction_releases"));

        using var submit = await ComplimentaryGrantFixture.PostAsync(admin, path, command);
        Assert.Equal(status, submit.StatusCode);
        Assert.Equal(code, await CatalogueAdminFixture.CodeAsync(submit));
        Assert.Equal(0L, await fixture.Trial.CountAsync("operational_restriction_releases"));
    }

    internal sealed record ReleaseRequest(long ExpectedVersion, string? ImpactDigest, Guid OperationKey, string Reason);

    internal static async Task<ReleaseRequest> PreviewReleaseAsync(SessionRefreshCookieBrowser admin, string path)
    {
        var impact = await ReadReleasePreviewAsync(admin, path);
        return Command(impact);
    }

    private static ReleaseRequest Command(JsonElement impact) => new(impact.GetProperty("version").GetInt64(),
        impact.GetProperty("impactDigest").GetString(), Guid.NewGuid(), "Security review completed.");

    private static async Task<JsonElement> ReadReleasePreviewAsync(SessionRefreshCookieBrowser admin, string path)
    {
        using var preview = await ComplimentaryGrantFixture.PostAsync(admin, path + "/preview", new { });
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        return await preview.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<Guid> LinkAsync(EntitlementDeliveryFixture fixture, Merchant shop, DateTimeOffset? paidThrough = null,
        Guid? existingAccount = null, Merchant? payer = null)
    {
        var account = existingAccount ?? await CreateAccountAsync(shop.Client);
        var now = fixture.Hosts.StatusClock.Now.ToOffset(TimeSpan.FromHours(5.5));
        var end = (paidThrough ?? new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, now.Offset).AddMonths(1))
            .ToOffset(TimeSpan.FromHours(5.5));
        var anchor = end.AddMonths(-1);
        var term = await SeedTermAsync(fixture.Hosts, account, new TermSeed(anchor.ToUniversalTime(),
            end.ToUniversalTime(), AnchorLocal: FormattableString.Invariant($"{anchor:yyyy-MM-dd HH:mm:ss}")));
        await EntitlementDeliveryFixture.LinkAsync(account, payer ?? shop, shop, term);
        return account;
    }

    internal static async Task<Guid> SuspendAsync(
        SessionRefreshCookieBrowser admin,
        string path,
        string scope,
        Guid? shopId,
        string mode = "Security")
    {
        using var preview = await ComplimentaryGrantFixture.PostAsync(admin, path + "/preview", new { scope, shopId });
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var impact = await preview.Content.ReadFromJsonAsync<JsonElement>();
        using var saved = await ComplimentaryGrantFixture.PostAsync(admin, path, new
        {
            scope,
            shopId,
            mode,
            expectedVersion = impact.GetProperty("version").GetInt64(),
            impactDigest = impact.GetProperty("impactDigest").GetString(),
            operationKey = Guid.NewGuid(),
            customerExplanation = "Contact support about shop access.",
            internalReason = "Security review.",
            reviewReference = "CASE-879"
        });
        Assert.True(saved.StatusCode == HttpStatusCode.Created, await saved.Content.ReadAsStringAsync());
        return (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<SessionRefreshCookieBrowser> SignInSecurityAsync(
        EntitlementDeliveryFixture fixture,
        params string[] alsoGranted)
    {
        using var owner = await fixture.Trial.Catalogue.SignInOwnerAsync();
        return await SignInOperatorAsync(fixture, owner, "release.security@example.test", ["security-administrator", .. alsoGranted]);
    }

    private static async Task<SessionRefreshCookieBrowser> SignInOperatorAsync(
        EntitlementDeliveryFixture fixture,
        SessionRefreshCookieBrowser owner,
        string email, string[] capabilities)
    {
        var catalogue = fixture.Trial.Catalogue;
        var seed = await catalogue.EnrollOperatorAsync(owner, email);
        await catalogue.GrantAsync(email, capabilities);
        return await catalogue.SignInOperatorAsync(seed, email);
    }
}
