namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class TrialExtensionTests
{
    /// <summary>
    /// Golden answers of the trial extension routes: preview, extension, same-operation replay and recovery, a stale
    /// preview and an unknown operation. Recorded in <c>wire-contracts/scenarios/TrialExtension.json</c>.
    /// </summary>
    [Fact]
    public async Task Extension_routes_answer_the_licensing_manager_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("TrialExtension");
        await using var fixture = await ShopTrialFixture.StartAsync(database);
        var (owner, account) = await StartTrialAsync(fixture);
        var manager = fixture.CatalogueManager!;
        var path = Path(account, owner.ShopId);

        using var previewed = await ComplimentaryGrantFixture.PostAsync(manager, path + "/preview",
            new
            {
                endsAt = End.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                reason = Reason,
                reviewReference = Review
            });
        await AdministrationAnswers.MatchAsync(goldens, "preview", previewed);
        var preview = await PreviewAsync(manager, path);
        var key = Guid.NewGuid();
        using var extended = await ComplimentaryGrantFixture.PostAsync(manager, path, Confirm(preview, key));
        await AdministrationAnswers.MatchAsync(goldens, "extended", extended);
        using var replayed = await ComplimentaryGrantFixture.PostAsync(manager, path, Confirm(preview, key));
        await AdministrationAnswers.MatchAsync(goldens, "extended replay", replayed);
        using var stale = await ComplimentaryGrantFixture.PostAsync(manager, path, Confirm(preview, Guid.NewGuid()));
        await AdministrationAnswers.MatchAsync(goldens, "stale preview", stale);
        using var recovered = await manager.SendAsync(HttpMethod.Get, $"{path}/operations/{key:D}");
        await AdministrationAnswers.MatchAsync(goldens, "recovered", recovered);
        using var unknown = await manager.SendAsync(HttpMethod.Get, $"{path}/operations/{Guid.NewGuid():D}");
        await AdministrationAnswers.MatchAsync(goldens, "unknown operation", unknown);
    }
}
