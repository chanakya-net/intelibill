using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Facts that move between accounts or close a whole account stay on the timeline that owns them: the source keeps
/// its term and finance references, the destination sees only the carried window, and an account closure stays
/// visible on every page and shop filter while any of its targets remains closed.
/// </summary>
public sealed partial class AccessTimelineTests
{
    private const string MoveFinance = "access-timeline.move.finance@example.test";
    private const string MoveManager = "access-timeline.move.manager@example.test";
    private const string MoveSupport = "access-timeline.move.support@example.test";

    [Fact]
    public async Task TransferAndRefundStayOnTheirOwnTimelines()
    {
        using var rsa = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var s = await CoverageTransferConsentTests.StartAsync(database, rsa);
        var doc = await CoverageTransferApprovalTests.AttachOriginalAsync(s);
        var confirmation = await RefundRequestTests.ConfirmationIdAsync(s.Source.Payer.Client, s.Source.Account, doc.Order);
        var request = await RefundApprovalTests.RequestRefundAsync(s.Source, doc.Order, confirmation, 3000L);
        var seeds = await EnrollMoveOperatorsAsync(s);
        var catalogue = s.F.Checkout.Trial.Catalogue;
        using var manager = await catalogue.SignInOperatorAsync(seeds[MoveManager], MoveManager);
        await CoverageTransferApprovalTests.ApplyTransferAsync(s, manager);
        await ApproveRefundAsync(s, request, seeds[MoveFinance]);

        var source = await ItemsAsync(manager, TimelinePath(s.Source.Account));
        var refund = Assert.Single(source, row => Kind(row) == "RefundAccessDecided");
        Assert.False(refund.TryGetProperty("relatedId", out _));
        Assert.DoesNotContain(request.ToString("D"), refund.GetRawText(), StringComparison.OrdinalIgnoreCase);
        var outgoing = Assert.Single(source, row => Kind(row) == "CoverageTransferredOut");
        Assert.Equal((s.Term, "transfer-progress"), (outgoing.GetProperty("termId").GetGuid(),
            outgoing.GetProperty("revisionSource").GetString()));
        Assert.Equal([s.North.ShopId], outgoing.GetProperty("shopIds").EnumerateArray().Select(shop => shop.GetGuid()));

        var destination = await ItemsAsync(manager, TimelinePath(s.Destination.Account, s.North.ShopId));
        var incoming = Assert.Single(destination);
        Assert.Equal(("CoverageTransferredIn", Id(outgoing)), (Kind(incoming), Id(incoming)));
        Assert.False(incoming.TryGetProperty("termId", out _));
        Assert.False(incoming.TryGetProperty("commercial", out _));
        Assert.DoesNotContain(s.Term.ToString("D"), JsonSerializer.Serialize(destination), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(doc.Order.ToString("D"), JsonSerializer.Serialize(destination), StringComparison.OrdinalIgnoreCase);
        var carried = await ShopAccessAsync(manager, s.Destination.Account, s.North.ShopId);
        Assert.Equal(("Active", "Paid"), (carried.State, carried.Basis));

        await AssertRefundReferencesAsync(s, seeds, request);
        await AssertFinanceGrantChangeAsync(s, seeds[MoveManager], request, doc.Order);
    }

    private static async Task AssertFinanceGrantChangeAsync(CoverageTransferConsentTests.Scenario s, string seed, Guid refund, Guid order)
    {
        var account = s.Source.Account;
        var catalogue = s.F.Checkout.Trial.Catalogue;
        using var platform = await catalogue.SignInOwnerAsync();
        await CatalogueAdminFixture.GrantAsync(platform, MoveManager, "billing", "licensing-manager");
        using var combined = await catalogue.SignInOperatorAsync(seed, MoveManager);
        var full = await ItemsAsync(combined, TimelinePath(account));
        var paid = Assert.Single(full, row => Kind(row) == "PaidTermRecorded" && Id(row) == s.Term);
        Assert.Equal(order, paid.GetProperty("commercial").GetProperty("orderId").GetGuid());
        var decided = Assert.Single(full, row => Kind(row) == "RefundAccessDecided");
        Assert.Equal(refund, decided.GetProperty("commercial").GetProperty("refundRequestId").GetGuid());
        var (_, cursor) = await PageAsync(combined, TimelinePath(account, query: "limit=1"));
        Assert.NotNull(cursor);

        await CatalogueAdminFixture.GrantAsync(platform, MoveManager, "licensing-manager");
        using var manager = await catalogue.SignInOperatorAsync(seed, MoveManager);
        using var continuation = await manager.SendAsync(HttpMethod.Get, TimelinePath(account, query: After(cursor!, 1)));
        Assert.Equal(HttpStatusCode.Conflict, continuation.StatusCode);
        var narrowed = await ItemsAsync(manager, TimelinePath(account));
        var price = Assert.Single(narrowed, row => Kind(row) == "PaidTermRecorded" && Id(row) == s.Term).GetProperty("commercial");
        Assert.True(price.GetProperty("pricePaise").GetInt64() > 0);
        Assert.False(price.TryGetProperty("orderId", out _));
        Assert.DoesNotContain(refund.ToString("D"), JsonSerializer.Serialize(narrowed), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Support reads the access decision; only Billing receives its approval and refund references.</summary>
    private static async Task AssertRefundReferencesAsync(
        CoverageTransferConsentTests.Scenario s,
        Dictionary<string, string> seeds,
        Guid request)
    {
        var catalogue = s.F.Checkout.Trial.Catalogue;
        using var support = await catalogue.SignInOperatorAsync(seeds[MoveSupport], MoveSupport);
        var plain = Assert.Single(await ItemsAsync(support, TimelinePath(s.Source.Account)), row => Kind(row) == "RefundAccessDecided");
        Assert.False(plain.TryGetProperty("relatedId", out _));
        Assert.False(plain.TryGetProperty("commercial", out _));
        Assert.DoesNotContain(request.ToString("D"), plain.GetRawText(), StringComparison.OrdinalIgnoreCase);
        using var finance = await catalogue.SignInOperatorAsync(seeds[MoveFinance], MoveFinance);
        var full = Assert.Single(await ItemsAsync(finance, TimelinePath(s.Source.Account)), row => Kind(row) == "RefundAccessDecided");
        Assert.Equal(Id(plain), Id(full));
        var approval = (Guid)(await s.F.ScalarAsync(
            $"SELECT approval_id FROM refund_access_decisions WHERE refund_request_id = '{request:D}'"))!;
        Assert.Equal((approval, request), (full.GetProperty("relatedId").GetGuid(),
            full.GetProperty("commercial").GetProperty("refundRequestId").GetGuid()));
    }

    private static async Task<Dictionary<string, string>> EnrollMoveOperatorsAsync(CoverageTransferConsentTests.Scenario s)
    {
        using var owner = await s.F.Checkout.Trial.Catalogue.SignInOwnerAsync();
        return new()
        {
            [MoveFinance] = await InvoiceAttachmentTests.EnrollAsync(s.F.Checkout, owner, MoveFinance, "billing"),
            [MoveManager] = await InvoiceAttachmentTests.EnrollAsync(s.F.Checkout, owner, MoveManager, "licensing-manager"),
            [MoveSupport] = await InvoiceAttachmentTests.EnrollAsync(s.F.Checkout, owner, MoveSupport, "support"),
        };
    }

    /// <summary>A fresh-MFA Billing operator approves the pre-transfer refund, preserving access, as in CommercialAcceptance.</summary>
    private static async Task ApproveRefundAsync(CoverageTransferConsentTests.Scenario s, Guid request, string financeSeed)
    {
        var clock = s.F.Checkout.Trial.Catalogue.Clock;
        clock.Advanced += now => RefundApprovalTests.SetCredentialTime(s.F, now);
        using var finance = await s.F.Checkout.Trial.Catalogue.SignInOperatorAsync(financeSeed, MoveFinance);
        RefundApprovalTests.SetCredentialTime(s.F, clock.GetUtcNow());
        var account = s.Source.Account;
        var preview = await RefundApprovalTests.PreviewAsync(finance, account, request, 3000L, "Preserve");
        await RefundApprovalTests.ReadAsync(await RefundApprovalTests.ApproveAsync(finance, account, request,
            RefundApprovalTests.Command(preview, 3000L, "Preserve")), HttpStatusCode.Created);
        await RefundReconciliationTests.PumpRefundsAsync(s.F);
    }

    [Fact]
    public async Task AccountClosureStaysVisibleAcrossShopPagesAndFilters()
    {
        await using var fixture = await StartAsync();
        var (payer, account) = await OpenPaidShopAsync(fixture);
        var (second, _) = await OpenPaidShopAsync(fixture, payer, account);
        var proposal = await ShopAccountClosureTests.ProposeAsync(payer, account);
        await ShopAccountClosureTests.ConsentAsync(payer, proposal.GetProperty("id").GetGuid());
        await ShopAccountClosureTests.ConsentAsync(second, proposal.GetProperty("id").GetGuid());
        using (var confirmed = await ShopAccountClosureTests.ConfirmAccountAsync(payer, account, proposal))
        {
            Assert.True(confirmed.IsSuccessStatusCode, await confirmed.Content.ReadAsStringAsync());
        }

        var closure = (Guid)(await LicensingPostgreSqlFixture.ReadScalarAsync(fixture.Hosts.LicensingOwner,
            $"SELECT id FROM operational_closures WHERE account_id = '{account:D}' AND shop_id IS NULL"))!;
        var closedAt = (DateTime)(await LicensingPostgreSqlFixture.ReadScalarAsync(fixture.Hosts.LicensingOwner,
            $"SELECT recorded_at FROM operational_closures WHERE id = '{closure:D}'"))!;
        await ReopenAsync(fixture, account, closure, second);

        using var platform = await SignInPlatformAsync(fixture);
        using var support = await SignInRoleAsync(fixture, platform, "support", "access-timeline-account-closure@example.test");
        var reopened = await ReadAsync(await support.SendAsync(HttpMethod.Get, OverviewPath(account, second.ShopId)));
        Assert.Equal(closedAt, reopened.GetProperty("account").GetProperty("closedAt").GetDateTimeOffset().UtcDateTime);
        Assert.Equal("Open", Assert.Single(reopened.GetProperty("items").EnumerateArray()).GetProperty("closure")
            .GetProperty("state").GetString());
        var first = await ReadAsync(await support.SendAsync(HttpMethod.Get, OverviewPath(account, query: "limit=1")));
        var after = await ReadAsync(await support.SendAsync(HttpMethod.Get,
            OverviewPath(account, query: After(first.GetProperty("nextCursor").GetString()!, 1))));
        foreach (var view in new[] { first, after })
        {
            Assert.Equal(closedAt, view.GetProperty("account").GetProperty("closedAt").GetDateTimeOffset().UtcDateTime);
        }

        var history = await ItemsAsync(support, TimelinePath(account, second.ShopId));
        Assert.Single(history, row => Kind(row) == "AccountClosed" && Id(row) == closure);
        Assert.Single(history, row => Kind(row) == "ShopReopened");
    }

    private static async Task ReopenAsync(EntitlementDeliveryFixture fixture, Guid account, Guid closure, Merchant owner)
    {
        using var manager = await ReviewedShopReopeningTests.SignInAsync(fixture);
        var route = $"/api/admin/accounts/{account:D}/closures/{closure:D}/shops/{owner.ShopId:D}/reopening";
        var impact = await ReviewedShopReopeningTests.PreviewAsync(manager, route);
        using var saved = await ComplimentaryGrantFixture.PostAsync(
            manager,
            route,
            await ReviewedShopReopeningTests.CommandAsync(impact, owner));
        Assert.True(saved.StatusCode == HttpStatusCode.Created, await saved.Content.ReadAsStringAsync());
    }
}
