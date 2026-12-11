using System.Net;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CoverageExceptionTests
{
    /// <summary>
    /// A complimentary grant for the incoming shop and the approval of a courtesy bridge covering the same window
    /// queue behind the billing account fence; whichever runs second sees the first and loses, so the shop never gets
    /// two complimentary windows.
    /// </summary>
    [Fact]
    public async Task GrantAndCourtesyBridgeApprovalRacingForOneShopCommitExactlyOne()
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var f = await StartPermitFixtureAsync(database, key, January31);
        var p = await f.PackageAsync(4, ["Central", "East", "North", "South"]);
        var (_, term) = await PurchaseAsync(p with { Shops = p.Shops[..2] }, "Month");
        await f.Checkout.Delivery.DrainAsync(true);
        await f.Checkout.Delivery.DrainAsync(false);
        f.At(EarlyStart);

        var cutover = EarlyStart.AddHours(4);
        var incoming = p.Shops[2];
        var id = await CreateConsentedExceptionAsync(f, p, term, EarlyStart, cutover, "CourtesyBridge", null,
            outgoingShop: p.Shops[1], incomingShop: incoming);
        const string email = "race.manager@example.test";
        var (approver, seed) = await f.Checkout.Trial.Catalogue.ManagerAsync(email);
        // A second session of the same manager, so neither request waits on the other's session lock.
        var granter = await f.Checkout.Trial.Catalogue.SignInOperatorAsync(seed, email);
        using var sessions = new RefundApprovalTests.Disposables(approver, granter);

        // Both operators preview the same account state before either writes.
        var approval = await AdminPreviewAsync(approver, p.Account, id);
        var grant = await ComplimentaryGrantFixture.PreviewAsync(granter, p.Account,
            ComplimentaryGrantFixture.Draft([incoming.ShopId], EarlyStart, cutover, memberAllowance: 5, reason: "Competing courtesy"));

        Task<HttpResponseMessage> approve, confirm;
        await using (var fence = await BillingAccountFence.HoldAsync(f.Hosts, p.Account))
        {
            approve = AdminApproveAsync(approver, p.Account, id, Guid.NewGuid(), approval, "Racing a grant for South");
            confirm = ComplimentaryGrantFixture.PostAsync(
                granter,
                ComplimentaryGrantFixture.Base(p.Account),
                ComplimentaryGrantFixture.Confirm(grant, Guid.NewGuid()));
            Assert.Equal(2L, await fence.WaitForBlockedAsync(2));
        }

        using var approved = await approve;
        using var granted = await confirm;
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict],
            new[] { approved.StatusCode, granted.StatusCode }.Order().ToArray());
        var approvalWon = approved.StatusCode == HttpStatusCode.Created;
        Assert.Equal(approvalWon ? "Grant.Overlap" : "Coverage.ExceptionChanged",
            await CatalogueAdminFixture.CodeAsync(approvalWon ? granted : approved));
        Assert.Equal(approvalWon ? 0L : 1L, await f.CountAsync("complimentary_grant_shops", $"shop_id='{incoming.ShopId}'"));
        Assert.Equal(approvalWon ? 1L : 0L, await f.CountAsync("coverage_replacement_exception_approvals",
            $"exception_id='{id}' AND state='Preparing'"));
    }
}
