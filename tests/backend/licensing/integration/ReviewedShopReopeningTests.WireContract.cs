using System.Net.Http.Json;
using System.Text.Json;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ReviewedShopReopeningTests
{
    /// <summary>
    /// Golden answers of the reviewed reopening routes: the preview, the reviewed decision, its replay and a preview of a
    /// reopened shop. Recorded in <c>wire-contracts/scenarios/Reopening.json</c>.
    /// </summary>
    [Fact]
    public async Task Reopening_routes_answer_the_licensing_manager_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("Reopening");
        var clock = new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() };
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, businessClock: clock);
        var (owner, _, route) = await CloseAsync(fixture, clock.Now);
        using var admin = await SignInAsync(fixture);

        using var previewed = await ComplimentaryGrantFixture.PostAsync(admin, route + "/preview", new { });
        await AdministrationAnswers.MatchAsync(goldens, "preview", previewed);
        var command = await CommandAsync(await previewed.Content.ReadFromJsonAsync<JsonElement>(), owner);
        using var reopened = await ComplimentaryGrantFixture.PostAsync(admin, route, command);
        await AdministrationAnswers.MatchAsync(goldens, "reopened", reopened);
        using var replayed = await ComplimentaryGrantFixture.PostAsync(admin, route, command);
        await AdministrationAnswers.MatchAsync(goldens, "reopened replay", replayed);
        using var mismatch = await ComplimentaryGrantFixture.PostAsync(admin, route, command with { Reason = "Another reason" });
        await AdministrationAnswers.MatchAsync(goldens, "payload mismatch", mismatch);
        using var again = await ComplimentaryGrantFixture.PostAsync(admin, route + "/preview", new { });
        await AdministrationAnswers.MatchAsync(goldens, "preview after reopening", again);
    }
}
