using static Intelibill.Licensing.Integration.Tests.RefundApprovalTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ProviderPaymentsContractTests
{
    [Fact]
    public async Task Refund_routes_answer_billing_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("ProviderRefunds");
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var (package, request, _, _) = await RefundApprovalTests.RequestedAsync(fixture, 6000);
        using var billing = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        var intake = AdminPath(package.Account);
        var path = RequestPath(package.Account, request);

        await MatchAsync(goldens, "intake", await billing.SendAsync(HttpMethod.Get, intake));
        await MatchAsync(goldens, "intake of one request", await billing.SendAsync(HttpMethod.Get, $"{intake}?request={request:D}"));
        await MatchAsync(goldens, "intake after the request", await billing.SendAsync(HttpMethod.Get, $"{intake}?after={request:D}"));
        var at = Instant.AddDays(3);
        var preview = await PreviewAsync(billing, package.Account, request, 4500, "EndAt", at);
        await MatchAsync(goldens, "approval preview", await TryPreviewAsync(billing, package.Account, request, 4500, "EndAt", at));
        await MatchAsync(goldens, "approval preview over the request",
            await TryPreviewAsync(billing, package.Account, request, 9000, "EndAt", at));
        var key = Guid.NewGuid();
        var command = Command(preview, 4500, "EndAt", at, key);
        await MatchAsync(goldens, "approved", await ApproveAsync(billing, package.Account, request, command));
        await MatchAsync(goldens, "approval replay", await ApproveAsync(billing, package.Account, request, command));
        await MatchAsync(goldens, "approval recovered",
            await billing.SendAsync(HttpMethod.Get, $"{path}/approvals/operations/{key:D}"));
        await MatchAsync(goldens, "approval unknown operation",
            await billing.SendAsync(HttpMethod.Get, $"{path}/approvals/operations/{Guid.NewGuid():D}"));

        await MatchAsync(goldens, "reconcile before a send",
            await ComplimentaryGrantFixture.PostAsync(billing, path + "/reconcile", new { }));
        await MatchAsync(goldens, "reconcile with an outcome",
            await ComplimentaryGrantFixture.PostAsync(billing, path + "/reconcile", new { outcome = "Processed" }));
        await MatchAsync(goldens, "simulator timeout",
            await ComplimentaryGrantFixture.PostAsync(billing, path + "/simulator", new { outcome = "Timeout" }));
        await MatchAsync(goldens, "simulator unknown outcome",
            await ComplimentaryGrantFixture.PostAsync(billing, path + "/simulator", new { outcome = "Lost" }));
        await RefundReconciliationTests.PumpRefundsAsync(fixture);
        await MatchAsync(goldens, "reconcile after a send",
            await ComplimentaryGrantFixture.PostAsync(billing, path + "/reconcile", new { }));
        await MatchAsync(goldens, "intake after approval", await billing.SendAsync(HttpMethod.Get, intake));
    }
}
