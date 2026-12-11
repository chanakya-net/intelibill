using System.Text.Json;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class RestrictionReleaseTests
{
    /// <summary>
    /// Golden answers of the suspension routes: suspension preview and save, replay, list and read, release preview,
    /// release and its replay, and an unknown suspension. Recorded in <c>wire-contracts/scenarios/Suspension.json</c>.
    /// </summary>
    [Fact]
    public async Task Suspension_routes_answer_the_security_administrator_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("Suspension");
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database,
            businessClock: new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() });
        var shop = await AccessStatusFixture.CreateTradingShopAsync(fixture.Hosts);
        var account = await LinkAsync(fixture, shop);
        using var admin = await SignInSecurityAsync(fixture);
        var path = $"/api/admin/accounts/{account:D}/restrictions";

        using var previewed = await ComplimentaryGrantFixture.PostAsync(admin, path + "/preview",
            new { scope = "Account", shopId = (Guid?)null });
        await AdministrationAnswers.MatchAsync(goldens, "preview", previewed);
        var impact = await previewed.Content.ReadFromJsonAsync<JsonElement>();
        var command = new
        {
            scope = "Account",
            shopId = (Guid?)null,
            mode = "Security",
            expectedVersion = impact.GetProperty("version").GetInt64(),
            impactDigest = impact.GetProperty("impactDigest").GetString(),
            operationKey = Guid.NewGuid(),
            customerExplanation = "Contact support about shop access.",
            internalReason = "Security review.",
            reviewReference = "CASE-879",
        };
        using var suspended = await ComplimentaryGrantFixture.PostAsync(admin, path, command);
        await AdministrationAnswers.MatchAsync(goldens, "suspended", suspended);
        var id = (await suspended.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var replayed = await ComplimentaryGrantFixture.PostAsync(admin, path, command);
        await AdministrationAnswers.MatchAsync(goldens, "suspended replay", replayed);
        using var listed = await admin.SendAsync(HttpMethod.Get, path);
        await AdministrationAnswers.MatchAsync(goldens, "listed", listed);
        using var read = await admin.SendAsync(HttpMethod.Get, $"{path}/{id:D}");
        await AdministrationAnswers.MatchAsync(goldens, "read", read);
        using var unknown = await admin.SendAsync(HttpMethod.Get, $"{path}/{Guid.NewGuid():D}");
        await AdministrationAnswers.MatchAsync(goldens, "read unknown", unknown);
        await MatchReleaseAsync(goldens, admin, $"{path}/{id:D}/release");
    }

    private static async Task MatchReleaseAsync(ScenarioGoldens goldens, SessionRefreshCookieBrowser admin, string path)
    {
        using var previewed = await ComplimentaryGrantFixture.PostAsync(admin, path + "/preview", new { });
        await AdministrationAnswers.MatchAsync(goldens, "release preview", previewed);
        var command = Command(await previewed.Content.ReadFromJsonAsync<JsonElement>());
        using var released = await ComplimentaryGrantFixture.PostAsync(admin, path, command);
        await AdministrationAnswers.MatchAsync(goldens, "released", released);
        using var replayed = await ComplimentaryGrantFixture.PostAsync(admin, path, command);
        await AdministrationAnswers.MatchAsync(goldens, "released replay", replayed);
        using var again = await ComplimentaryGrantFixture.PostAsync(admin, path + "/preview", new { });
        await AdministrationAnswers.MatchAsync(goldens, "release preview after release", again);
    }
}
