using static Intelibill.Licensing.Integration.Tests.ComplimentaryGrantFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ComplimentaryGrantTests
{
    /// <summary>
    /// Golden answers of the complimentary grant routes: preview, grant, same-operation replay and recovery, a stale
    /// preview and an unknown operation. Recorded in <c>wire-contracts/scenarios/ComplimentaryGrant.json</c>.
    /// </summary>
    [Fact]
    public async Task Grant_routes_answer_the_licensing_manager_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("ComplimentaryGrant");
        await using var fixture = await StartAsync(database);
        var (manager, _) = await fixture.ManagerAsync();
        using var session = manager;
        var (account, _, shops) = await fixture.SeedAccountAsync(2);
        var path = Base(account);

        using var previewed = await PostAsync(manager, path + "/preview", Draft(shops));
        await AdministrationAnswers.MatchAsync(goldens, "preview", previewed);
        var preview = await PreviewAsync(manager, account, Draft(shops));
        var key = Guid.NewGuid();
        using var granted = await PostAsync(manager, path, Confirm(preview, key));
        await AdministrationAnswers.MatchAsync(goldens, "granted", granted);
        using var replayed = await PostAsync(manager, path, Confirm(preview, key));
        await AdministrationAnswers.MatchAsync(goldens, "granted replay", replayed);
        using var stale = await PostAsync(manager, path, Confirm(preview, Guid.NewGuid()));
        await AdministrationAnswers.MatchAsync(goldens, "stale preview", stale);
        using var recovered = await manager.SendAsync(HttpMethod.Get, $"{path}/operations/{key:D}");
        await AdministrationAnswers.MatchAsync(goldens, "recovered", recovered);
        using var unknown = await manager.SendAsync(HttpMethod.Get, $"{path}/operations/{Guid.NewGuid():D}");
        await AdministrationAnswers.MatchAsync(goldens, "unknown operation", unknown);
    }
}
