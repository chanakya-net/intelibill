using System.Net;
using System.Security.Cryptography;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CataloguePublicationTests
{
    [Fact]
    public async Task FixturePublication_IsRefusedByDisabledLiveAndNonLocalHosts()
    {
        var mfaSettings = MfaEnrollmentTests.SignInMfaSettings();
        var settings = LocalSettings();
        foreach (var (name, value) in mfaSettings)
        {
            settings[name] = value;
        }

        settings["AdminSessions:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var fixture = await CatalogueAdminFixture.StartAsync(database, settings);
        var (manager, _) = await fixture.ManagerAsync();
        using var session = manager;
        var draft = await CreateTrialDraftAsync(manager);
        var path = $"/api/admin/trial-policy/versions/{draft}";
        var prepared = await PrepareAsync(manager, path, Guid.NewGuid(), 1);
        var settingsOverride = new Dictionary<string, string?>(settings, StringComparer.Ordinal);

        foreach (var (environment, mode) in new[]
                 {
                     ("Testing", "Disabled"), ("Testing", "Live"), ("Production", "LocalFixture"), ("Production", "Live"),
                 })
        {
            settingsOverride["CataloguePublication:Mode"] = mode;
#pragma warning disable CA2000 // The host must survive setup and remain available to the fixture.
            await using var alternate = new LicensingApiFactory(fixture.Runtime, environment: environment,
                clock: fixture.Clock, settings: settingsOverride);
#pragma warning restore CA2000
#pragma warning disable CA2000 // Keep the transport alive for its consuming client or fixture.
            using var actor = manager.Fork(AuditHistoryTests.RawClient(alternate));
#pragma warning restore CA2000
            using var denied = await actor.SendAsync(HttpMethod.Post, path + "/publish-preview",
                new { operationKey = Guid.NewGuid(), expectedVersion = 1, reason = "Local fixture" },
                await CatalogueAdminFixture.ProofAsync(actor));
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("Catalogue.PublicationNotApproved", await CatalogueAdminFixture.CodeAsync(denied));
            using var confirm = await ConfirmAsync(actor, path, prepared);
            Assert.Equal(HttpStatusCode.Conflict, confirm.StatusCode);
        }

        Assert.Equal(0L, await fixture.ScalarAsync("SELECT count(*) FROM catalogue_publications"));
        Assert.Equal(0L, await fixture.ScalarAsync("SELECT count(*) FROM published_catalogue_offers"));
    }

    [Fact]
    public async Task CompletePlanRequiresAllPricesAndPolicyVersions()
    {
        await using var fixture = await CatalogueAdminFixture.StartAsync(database, LocalSettings());
        var (manager, _) = await fixture.ManagerAsync();
        using var session = manager;
        var trial = await PublishTrialAsync(manager);
        foreach (var (field, value, status, code) in new (string, object?, HttpStatusCode, string)[]
                 {
                     ("annualPricePaise", null, HttpStatusCode.BadRequest, "Catalogue.Incomplete"),
                     ("extraShopAnnualPricePaise", null, HttpStatusCode.BadRequest, "Catalogue.Incomplete"),
                     ("refundPolicyVersion", null, HttpStatusCode.BadRequest, "Catalogue.Incomplete"),
                 })
        {
            var facts = PlanFacts(0);
            facts[field] = value;
            var plan = Guid.NewGuid();
            var draft = await SavePlanAsync(manager, plan, facts, HttpStatusCode.Created);
            var path = PlanPath(plan, draft.GetProperty("versionId").GetGuid());
            using var response = await manager.SendAsync(HttpMethod.Post, path + "/publish-preview",
                new { operationKey = Guid.NewGuid(), expectedVersion = 1, trialPolicyVersionId = trial, reason = "Local approval" },
                await CatalogueAdminFixture.ProofAsync(manager));
            Assert.Equal(status, response.StatusCode);
            Assert.Equal(code, await CatalogueAdminFixture.CodeAsync(response));
        }
        Assert.Equal(0L, await fixture.ScalarAsync("SELECT count(*) FROM catalogue_preparations WHERE plan_id IS NOT NULL"));
        Assert.Equal(0L, await fixture.ScalarAsync("SELECT count(*) FROM published_catalogue_offers"));
    }

    [Fact]
    public async Task OperationRecoveryIsActorBoundAndRechecksLiveAuthority()
    {
        await using var fixture = await CatalogueAdminFixture.StartAsync(database, LocalSettings());
        var (manager, seed) = await fixture.ManagerAsync();
        using var session = manager;
        var (other, _) = await fixture.ManagerAsync("second-catalogue-manager@example.test");
        using var otherSession = other;
        var draft = await CreateTrialDraftAsync(manager);
        var path = $"/api/admin/trial-policy/versions/{draft}";
        var key = Guid.NewGuid();
        var prepared = await PrepareAsync(manager, path, key, 1);
        var recoveryPath = "/api/admin/catalogue/operations/" + key;
        using var refused = await other.SendAsync(HttpMethod.Get, recoveryPath);
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        using var different = await manager.SendAsync(HttpMethod.Post, path + "/publish-preview",
            new { operationKey = key, expectedVersion = 1, reason = "Different commercial reason" },
            await CatalogueAdminFixture.ProofAsync(manager));
        Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);

        using var changedHash = await manager.SendAsync(HttpMethod.Post, path + "/publish",
            new { operationKey = key, expectedVersion = 1, snapshotHash = new string('0', 64), confirmed = true },
            await CatalogueAdminFixture.ProofAsync(manager));
        Assert.Equal(HttpStatusCode.Conflict, changedHash.StatusCode);
        using var confirmation = await ConfirmAsync(manager, path, prepared);
        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
        fixture.Clock.Advance(TimeSpan.FromMinutes(6));
        using var recoveredAfterWindow = await manager.SendAsync(HttpMethod.Get, recoveryPath);
        Assert.Equal(HttpStatusCode.OK, recoveredAfterWindow.StatusCode);
        Assert.Equal((await CatalogueAdminFixture.BodyAsync(confirmation)).GetRawText(),
            (await CatalogueAdminFixture.BodyAsync(recoveredAfterWindow)).GetRawText());
        using var fresh = await fixture.SignInOperatorAsync(seed);
        using var recovered = await fresh.SendAsync(HttpMethod.Get, recoveryPath);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        Assert.Equal((await CatalogueAdminFixture.BodyAsync(confirmation)).GetRawText(),
            (await CatalogueAdminFixture.BodyAsync(recovered)).GetRawText());
        await fixture.GrantAsync(AuditHistoryTests.Invitee);
        using var revoked = await fresh.SendAsync(HttpMethod.Get, recoveryPath);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }

    private static async Task<Guid> CreateTrialDraftAsync(SessionRefreshCookieBrowser manager, int maxConcurrentTrialShops = 2)
    {
        using var draft = await manager.SendAsync(HttpMethod.Put, CatalogueAdminFixture.Trial,
            new { expectedVersion = 0, activeMemberCap = 5, maxConcurrentTrialShops, trialTermsVersion = "trial-local-1" },
            await CatalogueAdminFixture.ProofAsync(manager));
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
        return (await CatalogueAdminFixture.BodyAsync(draft)).GetProperty("draft").GetProperty("versionId").GetGuid();
    }
}
