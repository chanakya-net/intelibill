using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.SimulatorPurchaseFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class AccessAttentionTests
{
    /// <summary>
    /// Ending exceptions cover latest trial extensions, de-duplicated complimentary grants (including two shops on a
    /// single grant and tied deadlines across two accounts), consumed courtesy bridges and open replacement-exception
    /// proposals separately with exact [startsAt, endsAt) and endingWithinMinutes boundaries. Pending capacity covers
    /// capacity increases and scheduled reductions, correlating events, generations, open unmatched cases and owner
    /// resolution guidance, and clearing on terminal application or review settlement.
    /// </summary>
    [Fact]
    public async Task EndingExceptionsAndCapacityOpenTheirOwningWorkflow()
    {
        using var permitKey = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var fixture = await CoverageExceptionTests.StartPermitFixtureAsync(
            database,
            permitKey,
            CapacityIncreaseQuoteTests.January31);
        AlignCredentialClock(fixture.Checkout.Delivery);
        var seedManager = fixture.Checkout.Trial.CatalogueManager!;

        var (pkgA, bridgeExceptionId, handoffId) = await ArrangeCourtesyBridgeAsync(fixture, seedManager);
        var (bridgeEndsAt, bridgeStartsAt) = await ReadBridgeIntervalAsync(fixture, handoffId);

        // 2. Account B & Account C: normal 2-shop grouped complimentary grant on B and 1-shop grant on C sharing the exact
        //    same tied deadline as the courtesy bridge cutover!
        var pkgB = await fixture.PackageAsync(2, ["Grant B1", "Grant B2"]);
        var pkgC = await fixture.PackageAsync(1, ["Grant C1"]);
        var (grantBId, grantBTermId, grantCId) = await CreateAccountGrantsAsync(seedManager, bridgeEndsAt, bridgeStartsAt, pkgB, pkgC);

        var (pkgD, termD, openProposalId, proposalExpiresAt) = await PrepareOpenProposalAsync(fixture);

        var (trialOwner, trialAccount, trialTermId, ext2End, latestExtensionId) = await PrepareExtendedTrialAsync(fixture, seedManager);

        var (redPkg, redTerm, schedule) = await PrepareScheduledReductionAsync(fixture);

        var (capPkg, capTerm) = await SlotAssignmentTests.PrepareAsync(fixture);
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Checkout.Delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        var (applyPkg, applyTerm) = await SlotAssignmentTests.PrepareAsync(fixture);

        var (increaseQuote, increaseAttempt) = await CapturePendingIncreaseAsync(fixture, capPkg, capTerm);

        var delivery = await PrepareReductionDeliveryAsync(fixture, applyPkg, applyTerm);
        using var platform = await AccessTimelineTests.SignInPlatformAsync(delivery);
        using var manager = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "licensing-manager",
            "access-attention-s2-manager@example.test");
        using var billing = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "billing",
            "access-attention-s2-billing@example.test");

        // Verify ExtendedTrial shows ONLY latest revision and honors ±1 us ending window.
        fixture.At(ext2End.AddMinutes(-90) - Microsecond);
        Assert.Empty(Items(
            await ReadAttentionAsync(manager, $"{Route}?accountId={trialAccount:D}&kind=EndingException&endingWithinMinutes=90"),
            "EndingException"));
        fixture.At(ext2End.AddMinutes(-90));
        await VerifyLatestTrialExtensionAsync(trialOwner, trialAccount, trialTermId, ext2End, latestExtensionId, manager);

        // Verify CourtesyBridge de-duplicates complimentary_grants and honors [startsAt, endsAt) + endingWithinMinutes.
        fixture.At(bridgeStartsAt - Microsecond);
        Assert.Empty(Items(
            await ReadAttentionAsync(manager, $"{Route}?accountId={pkgA.Account:D}&kind=EndingException"),
            "EndingException"));

        await VerifyEndingBridgeAsync(fixture, pkgA, bridgeExceptionId, handoffId, bridgeEndsAt, manager);

        await VerifyTiedGrantsAsync(pkgB, pkgC, grantBId, grantBTermId, grantCId, manager);

        await VerifyOpenProposalAsync(fixture, pkgD, termD, openProposalId, proposalExpiresAt, manager);

        await VerifyExceptionsExpiredAsync(fixture, pkgA, bridgeEndsAt, pkgB, manager);

        var caseId = await VerifyPendingCapacityAsync(fixture, capPkg, capTerm, increaseQuote, increaseAttempt, manager);

        await VerifyCapacityPermissionsAsync(capPkg, capTerm, manager, billing, caseId);

        await VerifyScheduledReductionAsync(fixture, redPkg, redTerm, schedule, applyPkg, billing);
    }

    private static async Task<(Shared.Contracts.V1.CheckoutQuoteV1, Guid)> CapturePendingIncreaseAsync(
        SubscriptionRenewalFixture fixture, Package capPkg, Guid capTerm)
    {
        var paidThrough = await UtcScalarAsync(
            fixture,
            $"SELECT ends_at FROM public.subscription_coverage_terms WHERE term_id = '{capTerm:D}'");
        var increaseQuote = await PaidCapacityIncreaseTests.IncreaseSeatsAsync(fixture, capPkg, capTerm, paidThrough, capacity: 4);
        var increaseAttempt = await StartPaymentAsync(capPkg, increaseQuote);
        await PostAsync(capPkg.Payer.Client, CapturePath(increaseQuote, increaseAttempt), new { outcome = "Captured" });
        AssertStatus(await VerifyAsync(capPkg.Payer.Client, increaseQuote, increaseAttempt), "Verified", "Pending", "NotApplicable");
        return (increaseQuote, increaseAttempt);
    }

    private static async Task<(Package, Guid, Shared.Contracts.V1.ScheduledCapacityReductionV1)> PrepareScheduledReductionAsync(
        SubscriptionRenewalFixture fixture)
    {
        // 5. Pending capacity: seed scheduled reduction first (PrepareAsync drains outbox), then fund capacity increase last
        //    so its capacity_increases row stays Pending until inspected.
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Checkout.Delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        fixture.At(CapacityIncreaseQuoteTests.January31);
        var (redPkg, redTerm) = await SlotAssignmentTests.PrepareAsync(fixture);
        var schedule = await ScheduleReductionAsync(fixture, redPkg, redTerm);
        return (redPkg, redTerm, schedule);
    }

    private static async Task<(AccessStatusFixture.Merchant, Guid, Guid, DateTimeOffset, Guid)> PrepareExtendedTrialAsync(
        SubscriptionRenewalFixture fixture, SessionRefreshCookieBrowser seedManager)
    {
        // 4. Extended trial on Account E (with 2 revisions so only latest revision is projected).
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Checkout.Delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        fixture.At(CapacityIncreaseQuoteTests.January31);
        var (trialOwner, trialAccount) = await TrialExtensionTests.StartTrialAsync(fixture.Checkout.Trial);
        var trialTermId = (Guid)(await fixture.ScalarAsync(
            $"SELECT term_id FROM public.trial_history WHERE account_id = '{trialAccount:D}' AND shop_id = '{trialOwner.ShopId:D}'"))!;
        var origTrialEnd = await UtcScalarAsync(
            fixture,
            $"SELECT ends_at FROM public.trial_history WHERE term_id = '{trialTermId:D}'");
        var trialExtPath = await ExtendTrialAsync(seedManager, trialOwner, trialAccount, origTrialEnd);

        var ext2End = origTrialEnd.AddDays(10);
        var latestExtensionId = await ExtendTrialAgainAsync(seedManager, trialExtPath, ext2End);
        return (trialOwner, trialAccount, trialTermId, ext2End, latestExtensionId);
    }

    private static async Task<(Package, Guid, Guid, DateTimeOffset)> PrepareOpenProposalAsync(
        SubscriptionRenewalFixture fixture)
    {
        // 3. Open replacement exception proposal on Account D (not yet approved).
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Checkout.Delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        fixture.At(CapacityIncreaseQuoteTests.January31);
        var (pkgD, termD) = await CoverageExceptionTests.PrepareWithTradingNorthAsync(fixture);
        var openProposalId = await CreateOpenProposalAsync(fixture, pkgD, termD);
        var proposalExpiresAt = await UtcScalarAsync(
            fixture,
            $"SELECT expires_at FROM public.coverage_replacement_exceptions WHERE exception_id = '{openProposalId:D}'");
        return (pkgD, termD, openProposalId, proposalExpiresAt);
    }

    private static async Task<(DateTimeOffset End, DateTimeOffset Start)> ReadBridgeIntervalAsync(
        SubscriptionRenewalFixture fixture, Guid handoffId)
    {
        var bridgeEndsAt = await UtcScalarAsync(
            fixture,
            $"SELECT cutover_at FROM public.paid_slot_handoffs WHERE handoff_id = '{handoffId:D}'");
        var bridgeStartsAt = await UtcScalarAsync(
            fixture,
            $"SELECT courtesy_starts_at FROM public.paid_slot_handoffs WHERE handoff_id = '{handoffId:D}'");
        return (bridgeEndsAt, bridgeStartsAt);
    }

    private static async Task<(SubscriptionRenewalFixture.Package pkgA, Guid bridgeExceptionId, Guid handoffId)> ArrangeCourtesyBridgeAsync(
        SubscriptionRenewalFixture fixture,
        SessionRefreshCookieBrowser seedManager)
    {
        // 1. Account A: consumed paid-slot handoff with a CourtesyBridge (must de-duplicate its complimentary_grants row).
        var (pkgA, termA) = await CoverageExceptionTests.PrepareWithTradingNorthAsync(fixture);
        var bridgeExceptionId = await CreateBridgeExceptionAsync(fixture, seedManager, pkgA, termA);

        await CoverageExceptionTests.DrainExceptionProtocolAsync(fixture);
        var handoffId = (Guid)(await fixture.ScalarAsync(
            $"SELECT handoff_id FROM public.paid_slot_handoffs WHERE exception_id = '{bridgeExceptionId:D}'"))!;
        return (pkgA, bridgeExceptionId, handoffId);
    }

    private static async Task<(Guid grantBId, Guid grantBTermId, Guid grantCId)> CreateAccountGrantsAsync(
        SessionRefreshCookieBrowser seedManager,
        DateTimeOffset bridgeEndsAt,
        DateTimeOffset bridgeStartsAt,
        Package pkgB,
        Package pkgC)
    {
        var grantB = await ComplimentaryGrantFixture.GrantAsync(
            seedManager,
            pkgB.Account,
            ComplimentaryGrantFixture.Draft([pkgB.Shops[0].ShopId, pkgB.Shops[1].ShopId], bridgeStartsAt, bridgeEndsAt));
        var grantBId = grantB.GetProperty("grantId").GetGuid();
        var grantBTermId = grantB.GetProperty("termId").GetGuid();
        var grantC = await ComplimentaryGrantFixture.GrantAsync(
            seedManager,
            pkgC.Account,
            ComplimentaryGrantFixture.Draft([pkgC.Shops[0].ShopId], bridgeStartsAt, bridgeEndsAt));
        var grantCId = grantC.GetProperty("grantId").GetGuid();
        return (grantBId, grantBTermId, grantCId);
    }

    private static async Task VerifyExceptionsExpiredAsync(
        SubscriptionRenewalFixture fixture,
        Package pkgA,
        DateTimeOffset bridgeEndsAt,
        Package pkgB,
        SessionRefreshCookieBrowser manager)
    {
        // At exact expiry instant (t == endsAt), active exceptions drop out (< endsAt).
        fixture.At(bridgeEndsAt);
        Assert.Empty(Items(
            await ReadAttentionAsync(manager, $"{Route}?accountId={pkgA.Account:D}&kind=EndingException"),
            "EndingException"));
        Assert.Empty(Items(
            await ReadAttentionAsync(manager, $"{Route}?accountId={pkgB.Account:D}&kind=EndingException"),
            "EndingException"));
    }
}
