using System.Net;
using System.Text.Json;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CataloguePublicationTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task TrialPublication_RequiresCompleteApprovedConfiguration()
    {
        await using var fixture = await CatalogueAdminFixture.StartAsync(database, LocalSettings());
        var (manager, _) = await fixture.ManagerAsync();
        using var session = manager;
        using var draft = await manager.SendAsync(HttpMethod.Put, CatalogueAdminFixture.Trial,
            new { expectedVersion = 0, activeMemberCap = 5 }, await CatalogueAdminFixture.ProofAsync(manager));
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
        var id = (await CatalogueAdminFixture.BodyAsync(draft)).GetProperty("draft").GetProperty("versionId").GetGuid();
        var path = $"/api/admin/trial-policy/versions/{id}";
        var operationKey = Guid.NewGuid();
        var proof = await CatalogueAdminFixture.ProofAsync(manager);
        using var refused = await manager.SendAsync(HttpMethod.Post, path + "/publish-preview",
            new { expectedVersion = 1, operationKey, reason = "Local verification" }, proof);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("Catalogue.Incomplete", await CatalogueAdminFixture.CodeAsync(refused));
        using var complete = await manager.SendAsync(HttpMethod.Put, CatalogueAdminFixture.Trial,
            new
            {
                expectedVersion = 1,
                expectedDraftVersionId = id,
                activeMemberCap = 5,
                maxConcurrentTrialShops = 2,
                trialTermsVersion = "trial-local-1"
            }, proof);
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        using var preview = await manager.SendAsync(HttpMethod.Post, path + "/publish-preview",
            new { expectedVersion = 2, operationKey, reason = "Local verification" }, proof);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var prepared = await CatalogueAdminFixture.BodyAsync(preview);
        Assert.True(prepared.GetProperty("snapshot").GetProperty("developmentFixture").GetBoolean());
        Assert.Equal(1, await fixture.ScalarAsync($"SELECT status FROM trial_policy_versions WHERE id = '{id}'"));
        using var published = await manager.SendAsync(
            HttpMethod.Post,
            path + "/publish",
            new
            {
                expectedVersion = 2,
                operationKey,
                snapshotHash = prepared.GetProperty("snapshotHash").GetString(),
                confirmed = true,
                otp = manager.NextTotp(),
            },
            proof);
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        Assert.Equal(2, await fixture.ScalarAsync($"SELECT status FROM trial_policy_versions WHERE id = '{id}'"));
    }

    [Fact]
    public async Task PlanPublication_ExposesOnlyTheConfirmedCompleteSnapshot()
    {
        await using var fixture = await CatalogueAdminFixture.StartAsync(database, LocalSettings());
        var (manager, _) = await fixture.ManagerAsync();
        using var session = manager;
        var trial = await PublishTrialAsync(manager);
        var planId = Guid.NewGuid();
        var draft = await SavePlanAsync(manager, planId, PlanFacts(0), HttpStatusCode.Created);
        var versionId = draft.GetProperty("versionId").GetGuid();
        var path = $"/api/admin/plans/{planId}/versions/{versionId}";
        var key = Guid.NewGuid();
        fixture.Clock.Advance(TimeSpan.FromMinutes(6));
        var prepared = await PrepareAsync(manager, path, key, 1, trial);
        var terms = prepared.GetProperty("snapshot").GetProperty("plan");
        Assert.Equal(0, terms.GetProperty("monthlyPricePaise").GetInt64());
        Assert.Equal("TaxInclusiveFinal", terms.GetProperty("priceBasis").GetString());
        Assert.Equal(trial, terms.GetProperty("trialPolicy").GetProperty("versionId").GetGuid());
        Assert.Equal(1, await fixture.ScalarAsync($"SELECT status FROM plan_versions WHERE id = '{versionId}'"));

        using var missingOtp = await ConfirmWithOtpAsync(manager, path, prepared, otp: null);
        Assert.Equal(HttpStatusCode.BadRequest, missingOtp.StatusCode);
        Assert.Equal("Mfa.InvalidProof", await CatalogueAdminFixture.CodeAsync(missingOtp));
        Assert.Equal(1, await fixture.ScalarAsync($"SELECT status FROM plan_versions WHERE id = '{versionId}'"));

        using var confirmed = await ConfirmAsync(manager, path, prepared);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.Equal(2, await fixture.ScalarAsync($"SELECT status FROM plan_versions WHERE id = '{versionId}'"));
    }

    internal static Dictionary<string, string?> LocalSettings() => new()
    {
        ["CataloguePublication:Mode"] = "LocalFixture",
        ["CataloguePublication:Revision"] = "local-1",
        ["CataloguePublication:PriceBasis"] = "TaxInclusiveFinal",
        ["CataloguePublication:AccountingTreatmentReference"] = "fixture-accounting",
    };

    internal static Dictionary<string, object?> PlanFacts(int version, long annualPrice = 120000) => new()
    {
        ["expectedVersion"] = version,
        ["kind"] = "multi-shop",
        ["name"] = "Local growth",
        ["monthlyPricePaise"] = 0L,
        ["annualPricePaise"] = annualPrice,
        ["includedShops"] = 3,
        ["membersPerShop"] = 5,
        ["extraShopsOffered"] = true,
        ["extraShopMonthlyPricePaise"] = 15000L,
        ["extraShopAnnualPricePaise"] = 150000L,
        ["customerTermsVersion"] = "customer-local-1",
        ["refundPolicyVersion"] = "refund-local-1",
    };

    internal static async Task<Guid> PublishTrialAsync(SessionRefreshCookieBrowser manager, int maxConcurrentTrialShops = 2)
    {
        var id = await CreateTrialDraftAsync(manager, maxConcurrentTrialShops);
        var path = $"/api/admin/trial-policy/versions/{id}";
        var prepared = await PrepareAsync(manager, path, Guid.NewGuid(), 1);
        using var published = await ConfirmAsync(manager, path, prepared);
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        return id;
    }

    internal static async Task<JsonElement> SavePlanAsync(SessionRefreshCookieBrowser manager, Guid planId, object body,
        HttpStatusCode status)
    {
        using var response = await CatalogueAdminFixture.PutPlanAsync(manager, planId, body);
        Assert.Equal(status, response.StatusCode);
        return status is HttpStatusCode.Created or HttpStatusCode.OK
            ? (await CatalogueAdminFixture.BodyAsync(response)).GetProperty("draft") : default;
    }

    internal static async Task<JsonElement> PrepareAsync(SessionRefreshCookieBrowser manager, string path, Guid key, int expected,
        Guid? trial = null)
    {
        using var response = await manager.SendAsync(HttpMethod.Post, path + "/publish-preview",
            new { operationKey = key, expectedVersion = expected, trialPolicyVersionId = trial, reason = "Local verification" },
            await CatalogueAdminFixture.ProofAsync(manager));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await CatalogueAdminFixture.BodyAsync(response);
    }

    internal static Task<HttpResponseMessage> ConfirmAsync(SessionRefreshCookieBrowser manager, string path, JsonElement prepared) =>
        ConfirmWithOtpAsync(manager, path, prepared, manager.NextTotp());

    internal static async Task<HttpResponseMessage> ConfirmWithOtpAsync(
        SessionRefreshCookieBrowser manager,
        string path,
        JsonElement prepared,
        string? otp) =>
        await manager.SendAsync(HttpMethod.Post, path + "/publish", new
        {
            operationKey = prepared.GetProperty("operationKey").GetGuid(),
            expectedVersion = prepared.GetProperty("expectedVersion").GetInt32(),
            snapshotHash = prepared.GetProperty("snapshotHash").GetString(),
            confirmed = true,
            otp,
        }, await CatalogueAdminFixture.ProofAsync(manager));
}
