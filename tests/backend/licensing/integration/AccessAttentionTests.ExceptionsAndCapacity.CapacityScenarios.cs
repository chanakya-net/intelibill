using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.SimulatorPurchaseFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class AccessAttentionTests
{
    private static async Task<Guid> CreateBridgeExceptionAsync(
        SubscriptionRenewalFixture fixture,
        SessionRefreshCookieBrowser seedManager,
        Package pkgA,
        Guid termA)
    {
        var permitA = await CoverageExceptionTests.IssueRealPermitAsync(
            fixture,
            pkgA.Shops[2],
            CoverageExceptionTests.EarlyStart,
            deliverObservation: true);
        var bridgeExceptionId = await CoverageExceptionTests.CreateConsentedExceptionAsync(
            fixture,
            pkgA,
            termA,
            CoverageExceptionTests.EarlyStart,
            permitA.ValidUntil,
            "CourtesyBridge",
            permitA.ValidUntil);
        var previewA = await CoverageExceptionTests.AdminPreviewAsync(seedManager, pkgA.Account, bridgeExceptionId);
        using (var approved = await CoverageExceptionTests.AdminApproveAsync(
            seedManager,
            pkgA.Account,
            bridgeExceptionId,
            Guid.NewGuid(),
            previewA,
            "Approve courtesy bridge for AccessAttention."))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.Created, await approved.Content.ReadAsStringAsync());
        }
        return bridgeExceptionId;
    }

    private static async Task<Guid> CreateOpenProposalAsync(
        SubscriptionRenewalFixture fixture,
        Package pkgD,
        Guid termD)
    {
        var permitD = await CoverageExceptionTests.IssueRealPermitAsync(
            fixture,
            pkgD.Shops[2],
            CoverageExceptionTests.EarlyStart,
            deliverObservation: true);
        var openProposalId = await CoverageExceptionTests.CreateConsentedExceptionAsync(
            fixture,
            pkgD,
            termD,
            CoverageExceptionTests.EarlyStart,
            permitD.ValidUntil,
            "Wait",
            permitD.ValidUntil);
        return openProposalId;
    }

    private static async Task<string> ExtendTrialAsync(
        SessionRefreshCookieBrowser seedManager,
        AccessStatusFixture.Merchant trialOwner,
        Guid trialAccount,
        DateTimeOffset origTrialEnd)
    {
        var trialExtPath = $"/api/admin/accounts/{trialAccount:D}/shops/{trialOwner.ShopId:D}/trial-extensions";
        var ext1End = origTrialEnd.AddDays(5);
        var ext1Preview = await TrialExtensionTests.PreviewAsync(seedManager, trialExtPath, ext1End);
        using (var ext1Res = await ComplimentaryGrantFixture.PostAsync(
            seedManager,
            trialExtPath,
            TrialExtensionTests.Confirm(ext1Preview, Guid.NewGuid())))
        {
            Assert.True(ext1Res.StatusCode == HttpStatusCode.Created, await ext1Res.Content.ReadAsStringAsync());
        }
        return trialExtPath;
    }

    private static async Task<Guid> ExtendTrialAgainAsync(
        SessionRefreshCookieBrowser seedManager,
        string trialExtPath,
        DateTimeOffset ext2End)
    {
        var ext2Preview = await TrialExtensionTests.PreviewAsync(seedManager, trialExtPath, ext2End);
        Guid latestExtensionId;
        using (var ext2Res = await ComplimentaryGrantFixture.PostAsync(
            seedManager,
            trialExtPath,
            TrialExtensionTests.Confirm(ext2Preview, Guid.NewGuid())))
        {
            var ext2Body = await ext2Res.Content.ReadAsStringAsync();
            Assert.True(ext2Res.StatusCode == HttpStatusCode.Created, ext2Body);
            latestExtensionId = JsonElement.Parse(ext2Body).GetProperty("extensionId").GetGuid();
        }
        return latestExtensionId;
    }

    private static async Task<Shared.Contracts.V1.ScheduledCapacityReductionV1> ScheduleReductionAsync(
        SubscriptionRenewalFixture fixture,
        Package redPkg,
        Guid redTerm)
    {
        var redEnd = await UtcScalarAsync(
            fixture,
            $"SELECT ends_at FROM public.subscription_coverage_terms WHERE term_id = '{redTerm:D}'");
        var targetPlan = await CapacityReductionTests.PublishReductionPlanAsync(
            fixture,
            "single-shop",
            "AccessAttention Reduction Target",
            1,
            2,
            6000);
        var redPreview = await CapacityReductionTests.CreatePreviewAsync(redPkg, redTerm, targetPlan, 1, 3, 5, redEnd);
        var schedule = await CapacityReductionTests.ScheduleAsync(redPkg, redTerm, redPreview, [redPkg.Shops[0].ShopId]);
        return schedule;
    }

    private static async Task<EntitlementDeliveryFixture> PrepareReductionDeliveryAsync(
        SubscriptionRenewalFixture fixture,
        Package applyPkg,
        Guid applyTerm)
    {
        var applyEnd = await UtcScalarAsync(
            fixture,
            $"SELECT ends_at FROM public.subscription_coverage_terms WHERE term_id = '{applyTerm:D}'");
        var applyQuote = await PaidCapacityIncreaseTests.IncreaseSeatsAsync(fixture, applyPkg, applyTerm, applyEnd, capacity: 4);
        var applyAttempt = await StartPaymentAsync(applyPkg, applyQuote);
        await PostAsync(applyPkg.Payer.Client, CapturePath(applyQuote, applyAttempt), new { outcome = "Captured" });
        AssertStatus(await VerifyAsync(applyPkg.Payer.Client, applyQuote, applyAttempt), "Verified", "Pending", "NotApplicable");

        // Now sign in distinct role readers for the assertions.
        var delivery = fixture.Checkout.Delivery;
        return delivery;
    }

    private static async Task VerifyLatestTrialExtensionAsync(
        AccessStatusFixture.Merchant trialOwner,
        Guid trialAccount,
        Guid trialTermId,
        DateTimeOffset ext2End,
        Guid latestExtensionId,
        SessionRefreshCookieBrowser manager)
    {
        var extRow = Assert.Single(Items(
            await ReadAttentionAsync(manager, $"{Route}?accountId={trialAccount:D}&kind=EndingException&endingWithinMinutes=90"),
            "EndingException"));
        Assert.Equal("ExtendedTrial", extRow.GetProperty("subKind").GetString());
        Assert.Equal(latestExtensionId, extRow.GetProperty("itemId").GetGuid());
        Assert.Equal(ext2End, extRow.GetProperty("expiresAt").GetDateTimeOffset());
        AssertAction(
            extRow,
            "ManageTrialExtension",
            accountId: trialAccount,
            shopId: trialOwner.ShopId,
            termId: trialTermId,
            focus: "trial");
    }

    private static async Task VerifyEndingBridgeAsync(
        SubscriptionRenewalFixture fixture,
        Package pkgA,
        Guid bridgeExceptionId,
        Guid handoffId,
        DateTimeOffset bridgeEndsAt,
        SessionRefreshCookieBrowser manager)
    {
        fixture.At(bridgeEndsAt.AddMinutes(-120) - Microsecond);
        Assert.Empty(Items(
            await ReadAttentionAsync(manager, $"{Route}?accountId={pkgA.Account:D}&kind=EndingException&endingWithinMinutes=120"),
            "EndingException"));

        fixture.At(bridgeEndsAt.AddMinutes(-120));
        var bridgeRow = Assert.Single(Items(
            await ReadAttentionAsync(manager, $"{Route}?accountId={pkgA.Account:D}&kind=EndingException&endingWithinMinutes=120"),
            "EndingException"));
        Assert.Equal("CourtesyBridge", bridgeRow.GetProperty("subKind").GetString());
        Assert.Equal(handoffId, bridgeRow.GetProperty("itemId").GetGuid());
        Assert.Equal(bridgeEndsAt, bridgeRow.GetProperty("expiresAt").GetDateTimeOffset());
        AssertAction(
            bridgeRow,
            "ReviewCoverageException",
            accountId: pkgA.Account,
            shopId: pkgA.Shops[3].ShopId,
            termId: bridgeRow.GetProperty("termId").GetGuid(),
            exceptionId: bridgeExceptionId);
    }

    private static async Task VerifyTiedGrantsAsync(
        Package pkgB,
        Package pkgC,
        Guid grantBId,
        Guid grantBTermId,
        Guid grantCId,
        SessionRefreshCookieBrowser manager)
    {
        // Two accounts (B & C) with tied deadlines and 2 shops on a single grant yield 1 grouped grant row for B + 1 for C.
        var allEndingAtTied = Items(
            await ReadAttentionAsync(manager, $"{Route}?kind=EndingException&endingWithinMinutes=120"),
            "EndingException");
        var grantBRow = Assert.Single(allEndingAtTied, r => r.GetProperty("itemId").GetGuid() == grantBId);
        Assert.Equal("ComplimentaryGrant", grantBRow.GetProperty("subKind").GetString());
        Assert.Equal(2, grantBRow.GetProperty("affectedShopCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, grantBRow.GetProperty("shopId").ValueKind);
        AssertAction(
            grantBRow,
            "ManageComplimentaryGrant",
            accountId: pkgB.Account,
            termId: grantBTermId,
            focus: "grant");

        var grantCRow = Assert.Single(allEndingAtTied, r => r.GetProperty("itemId").GetGuid() == grantCId);
        Assert.Equal(1, grantCRow.GetProperty("affectedShopCount").GetInt32());
        Assert.Equal(pkgC.Shops[0].ShopId, grantCRow.GetProperty("shopId").GetGuid());
    }

    private static async Task VerifyOpenProposalAsync(
        SubscriptionRenewalFixture fixture,
        Package pkgD,
        Guid termD,
        Guid openProposalId,
        DateTimeOffset proposalExpiresAt,
        SessionRefreshCookieBrowser manager)
    {
        // Open proposal appears separately with subKind ReplacementExceptionProposal.
        fixture.At(proposalExpiresAt.AddMinutes(-30));
        var proposalRow = Assert.Single(Items(
            await ReadAttentionAsync(
                manager,
                $"{Route}?accountId={pkgD.Account:D}&kind=EndingException&endingWithinMinutes=60"),
            "EndingException"));
        Assert.Equal("ReplacementExceptionProposal", proposalRow.GetProperty("subKind").GetString());
        Assert.Equal(openProposalId, proposalRow.GetProperty("itemId").GetGuid());
        Assert.Equal(proposalExpiresAt, proposalRow.GetProperty("expiresAt").GetDateTimeOffset());
        AssertAction(
            proposalRow,
            "ReviewCoverageException",
            accountId: pkgD.Account,
            shopId: pkgD.Shops[3].ShopId,
            termId: termD,
            exceptionId: openProposalId);
    }

    private static async Task<Guid> VerifyPendingCapacityAsync(
        SubscriptionRenewalFixture fixture,
        Package capPkg,
        Guid capTerm,
        Shared.Contracts.V1.CheckoutQuoteV1 increaseQuote,
        Guid increaseAttempt,
        SessionRefreshCookieBrowser manager)
    {
        // Verify PendingCapacity increase & reduction workflows + role-specific open-case linking.
        fixture.At(CapacityIncreaseQuoteTests.January31);
        var managerCap = Assert.Single(Items(
            await ReadAttentionAsync(manager, $"{Route}?accountId={capPkg.Account:D}&kind=PendingCapacity"),
            "PendingCapacity"));
        Assert.Equal("CapacityIncrease", managerCap.GetProperty("subKind").GetString());
        Assert.Equal(increaseQuote.OrderId, managerCap.GetProperty("itemId").GetGuid());
        Assert.Equal("Pending", managerCap.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.String, managerCap.GetProperty("delivery").GetProperty("eventId").ValueKind);
        Assert.True(managerCap.GetProperty("delivery").GetProperty("generation").GetInt64() >= 1L);
        AssertAction(
            managerCap,
            "InspectCapacity",
            accountId: capPkg.Account,
            termId: capTerm,
            focus: "capacity");

        var caseId = Guid.NewGuid();
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            UPDATE public.capacity_increases
            SET state = 'NeedsReview', reason = 'ReservationChanged'
            WHERE account_id = '{capPkg.Account:D}' AND order_id = '{increaseQuote.OrderId:D}';
            INSERT INTO public.unmatched_payments (
                case_id, account_id, order_id, attempt_id, classification,
                expected_amount_paise, expected_currency, observed_amount_paise, observed_currency,
                provider_id, receiving_account_id, environment, configuration_version,
                provider_payment_reference, observed_at, captured_at, created_at)
            VALUES (
                '{caseId:D}', '{capPkg.Account:D}', '{increaseQuote.OrderId:D}', '{increaseAttempt:D}', 'ReservationChanged',
                {increaseQuote.AmountPaise}, 'INR', {increaseQuote.AmountPaise}, 'INR',
                'development-simulator', 'local-simulator', 'Development', 'legacy-simulator/1',
                'sim-pay-{caseId:N}', '{CapacityIncreaseQuoteTests.January31:O}'::timestamptz,
                '{CapacityIncreaseQuoteTests.January31:O}'::timestamptz, '{CapacityIncreaseQuoteTests.January31:O}'::timestamptz);
            """);
        return caseId;
    }

    private static async Task VerifyCapacityPermissionsAsync(
        Package capPkg,
        Guid capTerm,
        SessionRefreshCookieBrowser manager,
        SessionRefreshCookieBrowser billing,
        Guid caseId)
    {
        var billingCap = Assert.Single(Items(
            await ReadAttentionAsync(billing, $"{Route}?accountId={capPkg.Account:D}&kind=PendingCapacity"),
            "PendingCapacity"));
        AssertAction(
            billingCap,
            "ReviewUnmatchedMoney",
            accountId: capPkg.Account,
            termId: capTerm,
            caseId: caseId);

        var managerCapNeedsReview = Assert.Single(Items(
            await ReadAttentionAsync(manager, $"{Route}?accountId={capPkg.Account:D}&kind=PendingCapacity"),
            "PendingCapacity"));
        AssertAction(
            managerCapNeedsReview,
            "InspectCapacity",
            accountId: capPkg.Account,
            termId: capTerm,
            caseId: null,
            focus: "capacity");

        // Real terminal payment-review decision (RecordNoAccessDecision) settles the NeedsReview capacity increase.
        using (var settled = await ComplimentaryGrantFixture.PostAsync(
            billing,
            $"/api/admin/accounts/{capPkg.Account:D}/payment-reviews/{caseId:D}/decisions",
            new Application.Payments.ReviewPaymentCommand(
                Guid.NewGuid(),
                0,
                "RecordNoAccessDecision",
                "Capacity increase settled with no access change",
                "REF-ACCESS-ATTENTION-CAP")))
        {
            Assert.True(settled.StatusCode == HttpStatusCode.Created, await settled.Content.ReadAsStringAsync());
        }

        Assert.Empty(Items(
            await ReadAttentionAsync(billing, $"{Route}?accountId={capPkg.Account:D}&kind=PendingCapacity"),
            "PendingCapacity"));
    }

    private static async Task VerifyScheduledReductionAsync(
        SubscriptionRenewalFixture fixture,
        Package redPkg,
        Guid redTerm,
        Shared.Contracts.V1.ScheduledCapacityReductionV1 schedule,
        Package applyPkg,
        SessionRefreshCookieBrowser billing)
    {
        var schedRow = Assert.Single(Items(
            await ReadAttentionAsync(billing, $"{Route}?accountId={redPkg.Account:D}&kind=PendingCapacity"),
            "PendingCapacity"));
        Assert.Equal("ScheduledCapacityReduction", schedRow.GetProperty("subKind").GetString());
        Assert.Equal(schedule.ScheduleId, schedRow.GetProperty("itemId").GetGuid());
        Assert.Equal("Scheduled", schedRow.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, schedRow.GetProperty("actorGuidance").ValueKind);

        // Fund the scheduled reduction via real checkout -> transitions to Funded, then NeedsResolution shows MerchantBillingOwner.
        var redOrder = await AcceptAsync(redPkg, await CapacityReductionTests.CreateReductionOrderAsync(redPkg, redTerm, schedule));
        var redAttempt = await StartPaymentAsync(redPkg, redOrder);
        await PostAsync(redPkg.Payer.Client, CapturePath(redOrder, redAttempt), new { outcome = "Captured" });
        AssertStatus(await VerifyAsync(redPkg.Payer.Client, redOrder, redAttempt), "Verified", "Pending", "NotApplicable");
        var fundedRow = Assert.Single(Items(
            await ReadAttentionAsync(billing, $"{Route}?accountId={redPkg.Account:D}&kind=PendingCapacity"),
            "PendingCapacity"));
        Assert.Equal("Funded", fundedRow.GetProperty("status").GetString());

        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            UPDATE public.scheduled_capacity_reductions
            SET state = 'NeedsResolution', reason = 'ActiveMembersExceedAllowance', resolution_generation = 2
            WHERE account_id = '{redPkg.Account:D}' AND schedule_id = '{schedule.ScheduleId:D}';
            """);
        var needsResolution = Assert.Single(Items(
            await ReadAttentionAsync(billing, $"{Route}?accountId={redPkg.Account:D}&kind=PendingCapacity"),
            "PendingCapacity"));
        Assert.Equal("NeedsResolution", needsResolution.GetProperty("status").GetString());
        Assert.Equal("MerchantBillingOwner", needsResolution.GetProperty("actorGuidance").GetString());

        // Real terminal application on applyPkg clears PendingCapacity via normal merchant drain.
        var applyPending = Assert.Single(Items(
            await ReadAttentionAsync(billing, $"{Route}?accountId={applyPkg.Account:D}&kind=PendingCapacity"),
            "PendingCapacity"));
        var applyAt = applyPending.GetProperty("sourceAt").GetDateTimeOffset().AddSeconds(5);
        fixture.At(applyAt);
        fixture.Checkout.Delivery.Transport.LeaseClock.Now = applyAt;
        await CapacityReductionTests.DrainReductionAsync(fixture.Checkout.Delivery, rounds: 4);
        Assert.Empty(Items(
            await ReadAttentionAsync(billing, $"{Route}?accountId={applyPkg.Account:D}&kind=PendingCapacity"),
            "PendingCapacity"));
    }

    private static async Task<DateTimeOffset> UtcScalarAsync(SubscriptionRenewalFixture fixture, string sql) =>
        new((DateTime)(await fixture.ScalarAsync(sql))!, TimeSpan.Zero);
}
