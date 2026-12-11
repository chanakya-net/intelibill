using System.Text.Json;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Golden success answers for the provider catalogue routes, which had only refusals recorded: draft listing and saving,
/// trial and plan publication through preview, live TOTP confirmation, replay and operation recovery, publication
/// history, plan retirement and its recovery. Also pins a version conflict, a confirmation without its one-time code and
/// a body over the draft limit. Recorded in <c>wire-contracts/scenarios/CatalogueAdministration.json</c>.
/// </summary>
public sealed class CatalogueAdministrationContractTests(LicensingPostgreSqlFixture database,
    CatalogueAdministrationContractTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<CatalogueAdministrationContractTests.Goldens>
{
    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Store { get; } = new("CatalogueAdministration");

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }

    [Fact]
    public async Task Catalogue_routes_answer_the_licensing_manager_as_recorded()
    {
        await using var fixture = await CatalogueAdminFixture.StartAsync(database, CataloguePublicationTests.LocalSettings());
        var (manager, _) = await fixture.ManagerAsync();
        using var session = manager;

        await MatchAsync("plans empty", await manager.SendAsync(HttpMethod.Get, CatalogueAdminFixture.Plans));
        await MatchAsync("trial-draft empty", await manager.SendAsync(HttpMethod.Get, CatalogueAdminFixture.Trial));
        var trial = await DraftTrialAsync(manager);
        await PublishTrialAsync(manager, trial);
        var (plan, version) = await DraftPlanAsync(manager);
        await PublishPlanAsync(manager, plan, version, trial);
        await MatchAsync("history", await manager.SendAsync(HttpMethod.Get, "/api/admin/catalogue/history"));
        await RetireAsync(manager, plan, version);
    }

    private async Task<Guid> DraftTrialAsync(SessionRefreshCookieBrowser manager)
    {
        var created = await SendAsync(manager, HttpMethod.Put, CatalogueAdminFixture.Trial,
            new { expectedVersion = 0, activeMemberCap = 4, maxConcurrentTrialShops = 2, trialTermsVersion = "trial-local-1" });
        var id = await MatchAsync("trial-draft created", created, body => body.GetProperty("draft").GetProperty("versionId").GetGuid());
        var revised = new
        {
            expectedVersion = 1,
            expectedDraftVersionId = id,
            activeMemberCap = 5,
            maxConcurrentTrialShops = 2,
            trialTermsVersion = "trial-local-1"
        };
        await MatchAsync("trial-draft revised", await SendAsync(manager, HttpMethod.Put, CatalogueAdminFixture.Trial, revised));
        await MatchAsync("trial-draft version-conflict",
            await SendAsync(manager, HttpMethod.Put, CatalogueAdminFixture.Trial, revised));
        await MatchAsync("trial-draft read", await manager.SendAsync(HttpMethod.Get, CatalogueAdminFixture.Trial));
        return id;
    }

    private async Task PublishTrialAsync(SessionRefreshCookieBrowser manager, Guid trial)
    {
        var path = $"/api/admin/trial-policy/versions/{trial:D}";
        var key = Guid.NewGuid();
        var preview = new { operationKey = key, expectedVersion = 2, reason = "Local verification" };
        var prepared = await MatchAsync("trial publish-preview",
            await SendAsync(manager, HttpMethod.Post, path + "/publish-preview", preview), body => body);
        await MatchAsync("trial publish-preview replay", await SendAsync(manager, HttpMethod.Post, path + "/publish-preview", preview));
        await MatchAsync("trial publish", await CataloguePublicationTests.ConfirmAsync(manager, path, prepared));
        await MatchAsync("trial publish replay", await CataloguePublicationTests.ConfirmAsync(manager, path, prepared));
        await MatchAsync("trial operation recovered",
            await manager.SendAsync(HttpMethod.Get, $"/api/admin/catalogue/operations/{key:D}"));
        await MatchAsync("trial operation unknown",
            await manager.SendAsync(HttpMethod.Get, $"/api/admin/catalogue/operations/{Guid.NewGuid():D}"));
    }

    private async Task<(Guid Plan, Guid Version)> DraftPlanAsync(SessionRefreshCookieBrowser manager)
    {
        var plan = Guid.NewGuid();
        var created = await CatalogueAdminFixture.PutPlanAsync(manager, plan, CataloguePublicationTests.PlanFacts(0, 110000));
        var version = await MatchAsync("plan-draft created", created,
            body => body.GetProperty("draft").GetProperty("versionId").GetGuid());
        var facts = CataloguePublicationTests.PlanFacts(1);
        facts["expectedDraftVersionId"] = version;
        await MatchAsync("plan-draft revised", await CatalogueAdminFixture.PutPlanAsync(manager, plan, facts));
        var tooLarge = facts.ToDictionary(pair => pair.Key, pair => pair.Value);
        tooLarge["reason"] = new string('x', 4100);
        await MatchAsync("plan-draft too-large", await CatalogueAdminFixture.PutPlanAsync(manager, plan, tooLarge));
        await MatchAsync("plans listed", await manager.SendAsync(HttpMethod.Get, CatalogueAdminFixture.Plans));
        return (plan, version);
    }

    private async Task PublishPlanAsync(SessionRefreshCookieBrowser manager, Guid plan, Guid version, Guid trial)
    {
        var path = $"/api/admin/plans/{plan:D}/versions/{version:D}";
        var preview = new
        {
            operationKey = Guid.NewGuid(),
            expectedVersion = 2,
            trialPolicyVersionId = trial,
            reason = "Local verification"
        };
        var prepared = await MatchAsync("plan publish-preview",
            await SendAsync(manager, HttpMethod.Post, path + "/publish-preview", preview), body => body);
        await MatchAsync("plan publish missing-otp",
            await CataloguePublicationTests.ConfirmWithOtpAsync(manager, path, prepared, otp: null));
        await MatchAsync("plan publish", await CataloguePublicationTests.ConfirmAsync(manager, path, prepared));
    }

    private async Task RetireAsync(SessionRefreshCookieBrowser manager, Guid plan, Guid version)
    {
        var path = $"/api/admin/plans/{plan:D}/versions/{version:D}/retire";
        var key = Guid.NewGuid();
        var command = new { operationKey = key, expectedVersion = 3, reason = "Fixture offer withdrawn", confirmed = true };
        await MatchAsync("plan retired", await SendAsync(manager, HttpMethod.Post, path, command));
        await MatchAsync("plan retired replay", await SendAsync(manager, HttpMethod.Post, path, command));
        await MatchAsync("retirement recovered",
            await manager.SendAsync(HttpMethod.Get, $"/api/admin/catalogue/retirements/{key:D}"));
        await MatchAsync("retirement unknown",
            await manager.SendAsync(HttpMethod.Get, $"/api/admin/catalogue/retirements/{Guid.NewGuid():D}"));
    }

    private static async Task<HttpResponseMessage> SendAsync(SessionRefreshCookieBrowser manager, HttpMethod method, string path,
        object body) =>
        await manager.SendAsync(method, path, body, await CatalogueAdminFixture.ProofAsync(manager));

    private async Task MatchAsync(string caseName, HttpResponseMessage response)
    {
        using (response)
        {
            await AdministrationAnswers.MatchAsync(goldens.Store, caseName, response);
        }
    }

    /// <summary>Matches the answer, then reads what the scenario needs next from its unstabilised body.</summary>
    private async Task<T> MatchAsync<T>(string caseName, HttpResponseMessage response, Func<JsonElement, T> read)
    {
        using (response)
        {
            await response.Content.LoadIntoBufferAsync();
            var body = JsonElement.Parse(await response.Content.ReadAsStringAsync());
            await AdministrationAnswers.MatchAsync(goldens.Store, caseName, response);
            Assert.True(response.IsSuccessStatusCode, $"{caseName}: {(int)response.StatusCode}");
            return read(body);
        }
    }
}
