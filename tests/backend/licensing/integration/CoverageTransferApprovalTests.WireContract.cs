using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.CoverageTransferConsentTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CoverageTransferApprovalTests
{
    /// <summary>
    /// Golden answers of the provider coverage-transfer routes: the list, the review, approval, its replay, recovery and a
    /// changed payload. Recorded in <c>wire-contracts/scenarios/CoverageTransferApproval.json</c>.
    /// </summary>
    [Fact]
    public async Task Provider_transfer_routes_answer_the_licensing_manager_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("CoverageTransferApproval");
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var s = await StartAsync(database, key);
        var id = await ConsentedAsync(s, s.Permit.ValidUntil);
        var (manager, _) = await s.F.Checkout.Trial.Catalogue.ManagerAsync("golden.transfer@example.test");
        using var session = manager;
        // The two fixture hosts normally use independent identity clocks. A signed live exchange needs one instant.
        s.F.Hosts.Fixture.Clock.Now = s.F.Checkout.Trial.Catalogue.Clock.GetUtcNow();
        var list = $"/api/admin/accounts/{s.Source.Account}/coverage-transfers";
        var path = $"{list}/{id}";
        var csrf = await CatalogueAdminFixture.ProofAsync(manager);

        using var listed = await manager.SendAsync(HttpMethod.Get, list);
        await AdministrationAnswers.MatchAsync(goldens, "listed", listed);
        using var review = await manager.SendAsync(HttpMethod.Post, path + "/preview", new { }, csrf);
        await AdministrationAnswers.MatchAsync(goldens, "preview", review);
        var terms = JsonElement.Parse(await review.Content.ReadAsStringAsync());
        var operation = Guid.NewGuid();
        using var approved = await manager.SendAsync(HttpMethod.Post, path + "/approve", Approval(terms, operation), csrf);
        await AdministrationAnswers.MatchAsync(goldens, "approved", approved);
        using var replayed = await manager.SendAsync(HttpMethod.Post, path + "/approve", Approval(terms, operation), csrf);
        await AdministrationAnswers.MatchAsync(goldens, "approved replay", replayed);
        using var changed = await manager.SendAsync(HttpMethod.Post, path + "/approve",
            Approval(terms, operation, "Changed reason"), csrf);
        await AdministrationAnswers.MatchAsync(goldens, "payload mismatch", changed);
        using var recovered = await manager.SendAsync(HttpMethod.Get, path + $"/operations/{operation}");
        await AdministrationAnswers.MatchAsync(goldens, "recovered", recovered);
        using var unknown = await manager.SendAsync(HttpMethod.Get, path + $"/operations/{Guid.NewGuid()}");
        await AdministrationAnswers.MatchAsync(goldens, "unknown operation", unknown);
    }
}
