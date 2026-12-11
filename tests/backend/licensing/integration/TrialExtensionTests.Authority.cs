using System.Net;
using System.Net.Http.Headers;
using Intelibill.Domain.Enums;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class TrialExtensionTests
{
    [Fact]
    public async Task OnlyALiveLicensingManagerWithRecentMfaCanExtendOrRecover()
    {
        await using var fixture = await ShopTrialFixture.StartAsync(database);
        var (owner, account) = await StartTrialAsync(fixture);
        var path = Path(account, owner.ShopId);
        var manager = fixture.CatalogueManager!;
        var command = Confirm(await PreviewAsync(manager, path), Guid.NewGuid());
        var recovery = $"{path}/operations/{command.OperationKey:D}";

        using (var platform = await fixture.Catalogue.SignInOwnerAsync())
        {
            await AssertDeniedAsync(platform, path, command);
        }

        using (var transport = await ComplimentaryGrantFixture.PostAsync(manager, path, command, "https://foreign.example"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, transport.StatusCode);
        }

        using (var noCsrf = await manager.SendAsync(HttpMethod.Post, path, command))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noCsrf.StatusCode);
        }

        await AssertOtherSchemesDeniedAsync(fixture, path, command);

        using (var created = await ComplimentaryGrantFixture.PostAsync(manager, path, command))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        fixture.Catalogue.Clock.Advance(TimeSpan.FromMinutes(5));
        using (var stale = await ComplimentaryGrantFixture.PostAsync(manager, path, command))
        {
            Assert.Equal("TrialExtension.RecentMfaRequired", await CatalogueAdminFixture.CodeAsync(stale));
        }

        using (var staleRecovery = await manager.SendAsync(HttpMethod.Get, recovery))
        {
            Assert.Equal("TrialExtension.RecentMfaRequired", await CatalogueAdminFixture.CodeAsync(staleRecovery));
        }

        const string otherEmail = "other.manager@example.test";
        using var platformOwner = await fixture.Catalogue.SignInOwnerAsync();
        var seed = await fixture.Catalogue.EnrollOperatorAsync(platformOwner, otherEmail);
        await fixture.Catalogue.GrantAsync(otherEmail, "support", "billing", "security-administrator");
        using (var support = await fixture.Catalogue.SignInOperatorAsync(seed, otherEmail))
        {
            await AssertDeniedAsync(support, path, command);
        }

        fixture.Catalogue.Clock.Advance(TimeSpan.FromMinutes(10));
        await fixture.Catalogue.GrantAsync(otherEmail, CatalogueAdminFixture.Manager);
        using var other = await fixture.Catalogue.SignInOperatorAsync(seed, otherEmail);
        using var hidden = await other.SendAsync(HttpMethod.Get, recovery);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var reused = await ComplimentaryGrantFixture.PostAsync(other, path, command);
        Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
        Assert.DoesNotContain(Reason, await reused.Content.ReadAsStringAsync());
        Assert.Equal(1L, await fixture.CountAsync("trial_extension_receipts"));
    }

    [Fact]
    public async Task ShopsOutsideTheAccountOrWithoutATrialDiscloseNothing()
    {
        await using var fixture = await ShopTrialFixture.StartAsync(database);
        var (owner, account) = await StartTrialAsync(fixture);
        var other = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var otherAccount = await CreateAccountAsync(other.Client);
        await fixture.LinkAsync(otherAccount, other.UserId, other);
        var manager = fixture.CatalogueManager!;
        foreach (var path in new[] { Path(otherAccount, owner.ShopId), Path(otherAccount, other.ShopId) })
        {
            using var response = await ComplimentaryGrantFixture.PostAsync(manager, path + "/preview",
                new { endsAt = "2027-03-10T13:15:30Z", reason = Reason, reviewReference = Review });
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("TrialExtension.TrialNotFound", await CatalogueAdminFixture.CodeAsync(response));
        }
        Assert.Equal(0L, await fixture.CountAsync("trial_extensions"));
        Assert.NotEqual(account, otherAccount);
    }

    private static async Task AssertDeniedAsync(SessionRefreshCookieBrowser browser, string path, ExtensionCommand command)
    {
        using var preview = await ComplimentaryGrantFixture.PostAsync(browser, path + "/preview",
            new { command.EndsAt, command.Reason, command.ReviewReference });
        Assert.Equal(HttpStatusCode.Forbidden, preview.StatusCode);
        Assert.Equal("TrialExtension.AccessDenied", await CatalogueAdminFixture.CodeAsync(preview));
        using var write = await ComplimentaryGrantFixture.PostAsync(browser, path, command);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        using var recovery = await browser.SendAsync(HttpMethod.Get, $"{path}/operations/{command.OperationKey:D}");
        Assert.Equal(HttpStatusCode.Forbidden, recovery.StatusCode);
    }

    private static async Task AssertOtherSchemesDeniedAsync(ShopTrialFixture fixture, string path, ExtensionCommand command)
    {
        using var merchant = AuditHistoryTests.RawClient(fixture.Catalogue.Api);
        var token = AdminSignInTests.CreateMerchantToken(fixture.Catalogue.Clock.GetUtcNow());
        merchant.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var bearer = await merchant.GetAsync(new Uri($"{path}/operations/{command.OperationKey:D}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, bearer.StatusCode);

        using var local = new SessionRefreshCookieBrowser(AuditHistoryTests.RawClient(fixture.Catalogue.Api));
        local.Set("Intelibill.Admin.FixtureSession", CatalogueAdminFixture.FixtureToken);
        using var synthetic = await local.SendAsync(HttpMethod.Post, path, command);
        Assert.Equal(HttpStatusCode.Unauthorized, synthetic.StatusCode);
    }
}
