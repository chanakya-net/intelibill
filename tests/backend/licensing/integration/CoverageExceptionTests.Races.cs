using System.Net;
using System.Security.Cryptography;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CoverageExceptionTests
{
    [Fact]
    public async Task PermitIssuanceAndEarlyPaidCutoverSerializeInBothOrders()
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var f = await StartPermitFixtureAsync(database, key, January31);
        var (p, term) = await PrepareWithTradingNorthAsync(f);

        // Order 1: Exception requested & approved assuming no active permit (observedPermitDeadline = null),
        // while a real offline permit is issued on Merchant whose device observation has NOT been delivered to Licensing.
        var cutover = EarlyStart.AddHours(4);
        var withheldId = await CreateConsentedExceptionAsync(
            f,
            p,
            term,
            EarlyStart,
            cutover,
            "CourtesyBridge",
            observedPermitDeadline: null);
        var hiddenPermit = await IssueRealPermitAsync(f, p.Shops[2], EarlyStart, deliverObservation: false);

        var (manager, _) = await f.Checkout.Trial.Catalogue.ManagerAsync("race.manager@example.test");
        using var _ = manager;
        var withheldPreview = await AdminPreviewAsync(manager, p.Account, withheldId);
        using var approveWithheld = await AdminApproveAsync(manager, p.Account, withheldId, Guid.NewGuid(),
            withheldPreview, "Early switch before observation uploaded");
        Assert.Equal(HttpStatusCode.Created, approveWithheld.StatusCode);

        // Drain Prepare to Merchant, then Receipt back to Licensing.
        // Merchant fence inspection sees the hidden permit and refuses Prepare with UnseenPermitEvidence/PermitExceedsCutover.
        await DrainAtAsync(f, EarlyStart, licensing: true);
        await DrainAtAsync(f, EarlyStart, licensing: false);

        Assert.Equal(1L, await f.CountAsync("coverage_replacement_exceptions",
            $"exception_id='{withheldId}' AND state='Blocked' AND reason IN ('UnseenPermitEvidence','PermitExceedsCutover')"));
        Assert.Equal(1L, await f.CountAsync("coverage_replacement_exception_approvals",
            $"exception_id='{withheldId}' AND state='Refused' AND outcome_reason IN ('UnseenPermitEvidence','PermitExceedsCutover')"));
        Assert.Equal(0L, await f.CountAsync("paid_slot_handoffs", $"account_id='{p.Account}'"));
        Assert.Equal(0L, await f.CountAsync("complimentary_grants", $"account_id='{p.Account}'"));
        Assert.Equal(0L, await f.Checkout.Delivery.MerchantScalarAsync(
            $"SELECT count(*) FROM public.merchant_coverage_exception_cutoffs WHERE account_id='{p.Account}'"));

        // Order 2: Permit issued BETWEEN Prepare and Consume -> Consume sees changed permit digest and refuses!
        // The hidden observation was just delivered above; request with a later cutover (hiddenPermit.ValidUntil + 2h).
        var raceCutover = hiddenPermit.ValidUntil.AddHours(2);
        var raceId = await CreateConsentedExceptionAsync(f, p, term, EarlyStart, raceCutover, "CourtesyBridge",
            observedPermitDeadline: hiddenPermit.ValidUntil);
        var racePreview = await AdminPreviewAsync(manager, p.Account, raceId);
        using var approveRace = await AdminApproveAsync(manager, p.Account, raceId, Guid.NewGuid(),
            racePreview, "Approve with observed permit; second permit races before consume");
        Assert.Equal(HttpStatusCode.Created, approveRace.StatusCode);

        // Step 1: Deliver Prepare ONLY to Merchant (Merchant returns Prepared).
        await DrainAtAsync(f, EarlyStart, licensing: true);
        Assert.Equal(1L, await f.Checkout.Delivery.MerchantScalarAsync(
            $"SELECT count(*) FROM public.merchant_coverage_exception_decisions WHERE exception_id='{raceId}' AND outcome='Prepared'"));

        // Step 2: Before Consume executes on Merchant, issue a SECOND permit on North (changes permit digest & max end!).
        var secondPermit = await IssueRealPermitAsync(f, p.Shops[2], EarlyStart.AddMinutes(5), deliverObservation: false);
        Assert.True(secondPermit.ValidUntil >= hiddenPermit.ValidUntil);

        // Step 3: Drain Prepared receipt to Licensing -> Licensing queues Consume -> Consume reaches Merchant -> Refused!
        await DrainAtAsync(f, EarlyStart.AddMinutes(5), licensing: false);
        await DrainAtAsync(f, EarlyStart.AddMinutes(5), licensing: true);
        await DrainAtAsync(f, EarlyStart.AddMinutes(5), licensing: false);

        Assert.Equal(1L, await f.CountAsync("coverage_replacement_exceptions", $"exception_id='{raceId}' AND state='Blocked'"));
        Assert.Equal(0L, await f.CountAsync("paid_slot_handoffs", $"account_id='{p.Account}'"));
        Assert.Equal(0L, await f.CountAsync("complimentary_grants", $"account_id='{p.Account}'"));
        Assert.Equal(0L, await f.Checkout.Delivery.MerchantScalarAsync(
            $"SELECT count(*) FROM public.merchant_coverage_exception_cutoffs WHERE account_id='{p.Account}'"));

        await VerifyConsumedPermitAsync(f, p, term, manager, secondPermit);
    }

    private static async Task VerifyConsumedPermitAsync(
        SubscriptionRenewalFixture f,
        SubscriptionRenewalFixture.Package p,
        Guid term,
        SessionRefreshCookieBrowser manager,
        DevicePermitObservationTests.Permit secondPermit)
    {
        // Order 3: Consume wins -> durable cutoff committed on Merchant -> late permit issuance capped at <= cutoff.
        await DrainAtAsync(f, EarlyStart.AddMinutes(10), licensing: false);
        var finalCutover = secondPermit.ValidUntil;
        var winId = await CreateConsentedExceptionAsync(f, p, term, EarlyStart.AddMinutes(10), finalCutover,
            "CourtesyBridge", observedPermitDeadline: finalCutover);
        var winPreview = await AdminPreviewAsync(manager, p.Account, winId);
        using var approveWin = await AdminApproveAsync(manager, p.Account, winId, Guid.NewGuid(),
            winPreview, "Final approved handoff after all observed permits");
        Assert.Equal(HttpStatusCode.Created, approveWin.StatusCode);
        await DrainExceptionProtocolAsync(f, EarlyStart.AddMinutes(10));

        Assert.Equal(1L, await f.CountAsync("paid_slot_handoffs", $"exception_id='{winId}'"));
        Assert.Equal(1L, await f.Checkout.Delivery.MerchantScalarAsync(
            $"SELECT count(*) FROM public.merchant_coverage_exception_cutoffs WHERE exception_id='{winId}'"));

        // Issuing another permit on North while still before finalCutover caps its ValidUntil at <= finalCutover.
        var latePermit = await IssueRealPermitAsync(f, p.Shops[2], EarlyStart.AddMinutes(15), deliverObservation: false);
        Assert.True(latePermit.ValidUntil <= finalCutover,
            $"Late permit {latePermit.ValidUntil:O} exceeded cutoff {finalCutover:O}");
    }

    [Fact]
    public async Task ReleasedOutgoingShopCanIssuePermitsAfterFreshCoverage()
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var f = await StartPermitFixtureAsync(database, key, January31);
        var (p, term) = await PrepareWithTradingNorthAsync(f);
        var north = p.Shops[2];
        var oldPermit = await IssueRealPermitAsync(f, north, EarlyStart, deliverObservation: true);
        var cutover = oldPermit.ValidUntil;

        var id = await CreateConsentedExceptionAsync(f, p, term, EarlyStart, cutover, "CourtesyBridge", cutover);
        var (manager, _) = await f.Checkout.Trial.Catalogue.ManagerAsync("r001.manager@example.test");
        using var _ = manager;
        var preview = await AdminPreviewAsync(manager, p.Account, id);
        using var approved = await AdminApproveAsync(manager, p.Account, id, Guid.NewGuid(), preview,
            "Approved handoff before outgoing shop later buys fresh coverage");
        Assert.Equal(HttpStatusCode.Created, approved.StatusCode);
        await DrainExceptionProtocolAsync(f);

        var originalAffiliation = (Guid)(await f.Checkout.Delivery.MerchantScalarAsync(
            $"SELECT affiliation_request_id FROM public.shop_license_states WHERE shop_id = '{north.ShopId}'"))!;
        // Advance past cutover so North is released, then give North fresh coverage under the SAME affiliation.
        await CoverageReplacementTests.VerifyTradingAsync(f, p, cutover, "Licence.Expired", "Allowed", deliverReceipts: true);
        var afterCutover = cutover.AddHours(1);
        f.At(afterCutover);
        var (_, freshTerm) = await SubscriptionRenewalFixture.PurchaseAsync(p with { Shops = [north] }, "Month");
        Assert.NotEqual(term, freshTerm);
        await DrainAtAsync(f, afterCutover, licensing: true);
        await DrainAtAsync(f, afterCutover, licensing: false);

        Assert.Equal(originalAffiliation, (Guid)(await f.Checkout.Delivery.MerchantScalarAsync(
            $"SELECT affiliation_request_id FROM public.shop_license_states WHERE shop_id = '{north.ShopId}'"))!);
        Assert.Equal(freshTerm, (Guid)(await f.Checkout.Delivery.MerchantScalarAsync(
            $"SELECT term_id FROM public.shop_license_states WHERE shop_id = '{north.ShopId}'"))!);

        // Issuing a real offline permit under the fresh term succeeds as merchant_runtime with valid_until beyond the old cutoff.
        var freshPermit = await IssueRealPermitAsync(f, north, afterCutover, deliverObservation: true, device: "North re-covered till");
        Assert.True(freshPermit.ValidUntil > cutover, $"Expected {freshPermit.ValidUntil:O} > old cutoff {cutover:O}");
        Assert.True(freshPermit.NotBefore >= afterCutover);
    }

    internal static async Task DrainAtAsync(SubscriptionRenewalFixture f, DateTimeOffset at, bool licensing)
    {
        var sessionClock = f.Hosts.Fixture.Clock;
        var original = sessionClock.Now;
        try
        {
            sessionClock.Now = at;
            f.Checkout.Delivery.Transport.LeaseClock.Now = at.AddSeconds(1);
            await f.Checkout.Delivery.DrainAsync(licensing);
        }
        finally { sessionClock.Now = original; }
    }

    internal static async Task DrainExceptionProtocolAsync(SubscriptionRenewalFixture f, DateTimeOffset? at = null)
    {
        var instant = at ?? f.Checkout.CheckoutClock.Now;
        for (var i = 0; i < 4; i++)
        {
            await DrainAtAsync(f, instant, licensing: true);
            await DrainAtAsync(f, instant, licensing: false);
        }
    }
}
