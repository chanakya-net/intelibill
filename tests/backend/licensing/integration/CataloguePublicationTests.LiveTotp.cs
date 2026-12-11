using System.Net;
using System.Security.Cryptography;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CataloguePublicationTests
{
    [Fact]
    public async Task LiveModePublication_SucceedsWithLiveTotpAndArbitraryPolicyVersionsWithoutApprovedSnapshots()
    {
        var signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var mfaSettings = MfaEnrollmentTests.SignInMfaSettings();
        var bootstrapSettings = LocalSettings();
        foreach (var (key, value) in mfaSettings)
        {
            bootstrapSettings[key] = value;
        }

        bootstrapSettings["AdminSessions:SigningKey"] = signingKey;
        await using var fixture = await CatalogueAdminFixture.StartAsync(database, bootstrapSettings);
        var (manager, _) = await fixture.ManagerAsync();
        using var session = manager;

        var liveSettings = LiveSettings(signingKey, mfaSettings);
        await using var liveApi = new LicensingApiFactory(
            fixture.Runtime,
            environment: "Production",
            clock: fixture.Clock,
            settings: liveSettings);
        using var liveManager = manager.Fork(AuditHistoryTests.RawClient(liveApi));

        var trialId = await PublishLiveTrialAsync(liveManager, "live-trial-2026-v9");
        Assert.Equal(2, await fixture.ScalarAsync($"SELECT status FROM trial_policy_versions WHERE id = '{trialId}'"));
        Assert.Equal(2, await fixture.ScalarAsync($"SELECT source FROM trial_policy_versions WHERE id = '{trialId}'"));

        // Confirm that stale session MFA (> 5 minutes) does not block preview or live TOTP confirmation.
        fixture.Clock.Advance(TimeSpan.FromMinutes(6));
        var planId = Guid.NewGuid();
        var planFacts = PlanFacts(0, 299000);
        planFacts["name"] = "Commercial Growth";
        planFacts["customerTermsVersion"] = "live-terms-2026-v4";
        planFacts["refundPolicyVersion"] = "live-refund-2026-v2";
        var draft = await SavePlanAsync(liveManager, planId, planFacts, HttpStatusCode.Created);
        var versionId = draft.GetProperty("versionId").GetGuid();
        var path = PlanPath(planId, versionId);
        var prepared = await PrepareAsync(liveManager, path, Guid.NewGuid(), 1, trialId);
        Assert.False(prepared.GetProperty("snapshot").GetProperty("plan").GetProperty("developmentFixture").GetBoolean());

        using var published = await ConfirmAsync(liveManager, path, prepared);
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        var publishedBody = await CatalogueAdminFixture.BodyAsync(published);
        Assert.Equal(2, await fixture.ScalarAsync($"SELECT status FROM plan_versions WHERE id = '{versionId}'"));
        Assert.Equal(2, await fixture.ScalarAsync($"SELECT source FROM plan_versions WHERE id = '{versionId}'"));
        Assert.Equal(
            1L,
            await fixture.ScalarAsync(
                $"SELECT count(*) FROM published_catalogue_offers WHERE version_id = '{versionId}' AND NOT development_fixture"));

        // Idempotent replay of an already-published operationKey succeeds without needing or consuming a new OTP.
        using var replay = await ConfirmWithOtpAsync(liveManager, path, prepared, otp: null);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(publishedBody.GetRawText(), (await CatalogueAdminFixture.BodyAsync(replay)).GetRawText());

        await AssertNonTaxInclusivePriceBasisIsRefusedAsync(fixture, manager, liveSettings, trialId);
    }

    [Fact]
    public async Task PublicationConfirmation_RejectsMissingWrongAndReplayedTotpWithoutPublishing()
    {
        await using var fixture = await CatalogueAdminFixture.StartAsync(database, LocalSettings());
        var (manager, _) = await fixture.ManagerAsync();
        using var session = manager;

        var trialId = await CreateTrialDraftAsync(manager);
        var trialPath = $"/api/admin/trial-policy/versions/{trialId}";
        var trialPrepared = await PrepareAsync(manager, trialPath, Guid.NewGuid(), 1);

        using var missingOtp = await ConfirmWithOtpAsync(manager, trialPath, trialPrepared, otp: null);
        Assert.Equal(HttpStatusCode.BadRequest, missingOtp.StatusCode);
        Assert.Equal("Mfa.InvalidProof", await CatalogueAdminFixture.CodeAsync(missingOtp));

        var validTrialOtp = manager.NextTotp();
        var wrongOtp = validTrialOtp == "000000" ? "111111" : "000000";
        using var wrong = await ConfirmWithOtpAsync(manager, trialPath, trialPrepared, wrongOtp);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal("Mfa.InvalidProof", await CatalogueAdminFixture.CodeAsync(wrong));
        Assert.Equal(1, await fixture.ScalarAsync($"SELECT status FROM trial_policy_versions WHERE id = '{trialId}'"));

        using var trialPublished = await ConfirmWithOtpAsync(manager, trialPath, trialPrepared, validTrialOtp);
        Assert.Equal(HttpStatusCode.OK, trialPublished.StatusCode);
        Assert.Equal(2, await fixture.ScalarAsync($"SELECT status FROM trial_policy_versions WHERE id = '{trialId}'"));

        var planId = Guid.NewGuid();
        var draft = await SavePlanAsync(manager, planId, PlanFacts(0), HttpStatusCode.Created);
        var versionId = draft.GetProperty("versionId").GetGuid();
        var planPath = PlanPath(planId, versionId);
        var planPrepared = await PrepareAsync(manager, planPath, Guid.NewGuid(), 1, trialId);

        using var replayedOtp = await ConfirmWithOtpAsync(manager, planPath, planPrepared, validTrialOtp);
        Assert.Equal(HttpStatusCode.BadRequest, replayedOtp.StatusCode);
        Assert.Equal("Mfa.InvalidProof", await CatalogueAdminFixture.CodeAsync(replayedOtp));
        Assert.Equal(1, await fixture.ScalarAsync($"SELECT status FROM plan_versions WHERE id = '{versionId}'"));
        Assert.Equal(0L, await fixture.ScalarAsync("SELECT count(*) FROM published_catalogue_offers"));

        using var planPublished = await ConfirmAsync(manager, planPath, planPrepared);
        Assert.Equal(HttpStatusCode.OK, planPublished.StatusCode);
        Assert.Equal(2, await fixture.ScalarAsync($"SELECT status FROM plan_versions WHERE id = '{versionId}'"));
    }

    [Fact]
    public async Task PublicationConfirmation_ThrottlesRepeatedInvalidTotpAndPersistsAttempts()
    {
        await using var fixture = await CatalogueAdminFixture.StartAsync(database, LocalSettings());
        var (manager, _) = await fixture.ManagerAsync();
        using var session = manager;

        var trialId = await CreateTrialDraftAsync(manager);
        var path = $"/api/admin/trial-policy/versions/{trialId}";
        var prepared = await PrepareAsync(manager, path, Guid.NewGuid(), 1);
        var currentValid = manager.NextTotp();
        var wrongOtp = currentValid == "000000" ? "111111" : "000000";

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var refused = await ConfirmWithOtpAsync(manager, path, prepared, wrongOtp);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("Mfa.InvalidProof", await CatalogueAdminFixture.CodeAsync(refused));
        }

        var persistedAttempts = await fixture.ScalarAsync($"""
            SELECT t.attempts FROM admin_totp t
            JOIN admin_identities a ON a.id = t.admin_id
            WHERE lower(a.email) = lower('{AuditHistoryTests.Invitee}')
            """);
        Assert.Equal(5, persistedAttempts);

        using var throttled = await ConfirmWithOtpAsync(manager, path, prepared, currentValid);
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
        Assert.Equal("Mfa.Throttled", await CatalogueAdminFixture.CodeAsync(throttled));
        Assert.True(throttled.Headers.RetryAfter is not null);
        Assert.Equal(1, await fixture.ScalarAsync($"SELECT status FROM trial_policy_versions WHERE id = '{trialId}'"));

        fixture.Clock.Advance(TimeSpan.FromMinutes(16));
        await manager.RefreshAsync();
        using var recovered = await ConfirmAsync(manager, path, prepared);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        Assert.Equal(2, await fixture.ScalarAsync($"SELECT status FROM trial_policy_versions WHERE id = '{trialId}'"));
    }

    private static Dictionary<string, string?> LiveSettings(
        string signingKey,
        Dictionary<string, string?> mfaSettings)
    {
        var settings = new Dictionary<string, string?>(mfaSettings, StringComparer.Ordinal);
        settings["AdminSessions:SigningKey"] = signingKey;
        settings["CataloguePublication:Mode"] = "Live";
        settings["CataloguePublication:Revision"] = "live-v1";
        settings["CataloguePublication:PriceBasis"] = "TaxInclusiveFinal";
        settings["CataloguePublication:AccountingTreatmentReference"] = "live-accounting";
        return settings;
    }

    private static async Task<Guid> PublishLiveTrialAsync(SessionRefreshCookieBrowser manager, string termsVersion)
    {
        using var draft = await manager.SendAsync(
            HttpMethod.Put,
            CatalogueAdminFixture.Trial,
            new { expectedVersion = 0, activeMemberCap = 5, maxConcurrentTrialShops = 2, trialTermsVersion = termsVersion },
            await CatalogueAdminFixture.ProofAsync(manager));
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
        var id = (await CatalogueAdminFixture.BodyAsync(draft)).GetProperty("draft").GetProperty("versionId").GetGuid();
        var path = $"/api/admin/trial-policy/versions/{id}";
        var prepared = await PrepareAsync(manager, path, Guid.NewGuid(), 1);
        Assert.False(prepared.GetProperty("snapshot").GetProperty("developmentFixture").GetBoolean());
        using var published = await ConfirmAsync(manager, path, prepared);
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        return id;
    }

    private static async Task AssertNonTaxInclusivePriceBasisIsRefusedAsync(
        CatalogueAdminFixture fixture,
        SessionRefreshCookieBrowser manager,
        Dictionary<string, string?> baseLiveSettings,
        Guid trialId)
    {
        var exclusiveSettings = new Dictionary<string, string?>(baseLiveSettings, StringComparer.Ordinal)
        {
            ["CataloguePublication:PriceBasis"] = "TaxExclusive",
        };
        await using var exclusiveApi = new LicensingApiFactory(
            fixture.Runtime,
            environment: "Production",
            clock: fixture.Clock,
            settings: exclusiveSettings);
        using var actor = manager.Fork(AuditHistoryTests.RawClient(exclusiveApi));
        var planId = Guid.NewGuid();
        var draft = await SavePlanAsync(actor, planId, PlanFacts(0), HttpStatusCode.Created);
        var path = PlanPath(planId, draft.GetProperty("versionId").GetGuid());
        using var refused = await actor.SendAsync(
            HttpMethod.Post,
            path + "/publish-preview",
            new { operationKey = Guid.NewGuid(), expectedVersion = 1, trialPolicyVersionId = trialId, reason = "Check price basis" },
            await CatalogueAdminFixture.ProofAsync(actor));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("Catalogue.PublicationNotApproved", await CatalogueAdminFixture.CodeAsync(refused));
    }
}
