using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CoverageExceptionTests
{
    /// <summary>
    /// Golden answers of the provider coverage-replacement exception routes: the list, the preview, approval, its replay,
    /// recovery and an unknown operation. Recorded in <c>wire-contracts/scenarios/CoverageReplacementException.json</c>.
    /// </summary>
    [Fact]
    public async Task Provider_exception_routes_answer_the_licensing_manager_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("CoverageReplacementException");
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var f = await StartPermitFixtureAsync(database, key, January31);
        var (p, term) = await PrepareWithTradingNorthAsync(f);
        var permit = await IssueRealPermitAsync(f, p.Shops[2], EarlyStart, deliverObservation: true);
        var id = await CreateConsentedExceptionAsync(f, p, term, EarlyStart, permit.ValidUntil, "CourtesyBridge", permit.ValidUntil);
        var (manager, _) = await f.Checkout.Trial.Catalogue.ManagerAsync("golden.manager@example.test");
        using var session = manager;

        using var listed = await manager.SendAsync(HttpMethod.Get, AdminListPath(p.Account));
        await AdministrationAnswers.MatchAsync(goldens, "listed", listed);
        using var previewed = await manager.SendAsync(HttpMethod.Post, AdminPreviewPath(p.Account, id), new { },
            await CatalogueAdminFixture.ProofAsync(manager));
        await AdministrationAnswers.MatchAsync(goldens, "preview", previewed);
        var preview = JsonElement.Parse(await previewed.Content.ReadAsStringAsync());
        var operation = Guid.NewGuid();
        const string reason = "Verified lease transfer and explicit owner consents";
        using var approved = await AdminApproveAsync(manager, p.Account, id, operation, preview, reason);
        await AdministrationAnswers.MatchAsync(goldens, "approved", approved);
        using var replayed = await AdminApproveAsync(manager, p.Account, id, operation, preview, reason);
        await AdministrationAnswers.MatchAsync(goldens, "approved replay", replayed);
        using var mismatch = await AdminApproveAsync(manager, p.Account, id, operation, preview, "Different reason");
        await AdministrationAnswers.MatchAsync(goldens, "payload mismatch", mismatch);
        using var recovered = await manager.SendAsync(HttpMethod.Get, AdminRecoverPath(p.Account, id, operation));
        await AdministrationAnswers.MatchAsync(goldens, "recovered", recovered);
        using var unknown = await manager.SendAsync(HttpMethod.Get, AdminRecoverPath(p.Account, id, Guid.NewGuid()));
        await AdministrationAnswers.MatchAsync(goldens, "unknown operation", unknown);
    }
}
