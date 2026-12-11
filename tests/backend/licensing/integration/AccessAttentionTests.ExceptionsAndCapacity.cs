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

        // 1. Account A: consumed paid-slot handoff with a CourtesyBridge (must de-duplicate its complimentary_grants row).
        var (pkgA, termA) = await CoverageExceptionTests.PrepareWithTradingNorthAsync(fixture);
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

        await CoverageExceptionTests.DrainExceptionProtocolAsync(fixture);
        var handoffId = (Guid)(await fixture.ScalarAsync(
            $"SELECT handoff_id FROM public.paid_slot_handoffs WHERE exception_id = '{bridgeExceptionId:D}'"))!;
        var bridgeEndsAt = await UtcScalarAsync(
            fixture,
            $"SELECT cutover_at FROM public.paid_slot_handoffs WHERE handoff_id = '{handoffId:D}'");
        var bridgeStartsAt = await UtcScalarAsync(
            fixture,
            $"SELECT courtesy_starts_at FROM public.paid_slot_handoffs WHERE handoff_id = '{handoffId:D}'");

        // 2. Account B & Account C: normal 2-shop grouped complimentary grant on B and 1-shop grant on C sharing the exact
        //    same tied deadline as the courtesy bridge cutover!
        var pkgB = await fixture.PackageAsync(2, ["Grant B1", "Grant B2"]);
        var pkgC = await fixture.PackageAsync(1, ["Grant C1"]);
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

        // 3. Open replacement exception proposal on Account D (not yet approved).
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Checkout.Delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        fixture.At(CapacityIncreaseQuoteTests.January31);
        var (pkgD, termD) = await CoverageExceptionTests.PrepareWithTradingNorthAsync(fixture);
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
        var proposalExpiresAt = await UtcScalarAsync(
            fixture,
            $"SELECT expires_at FROM public.coverage_replacement_exceptions WHERE exception_id = '{openProposalId:D}'");

        // 4. Extended trial on Account E (with 2 revisions so only latest revision is projected).
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Checkout.Delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        fixture.At(CapacityIncreaseQuoteTests.January31);
        var (trialOwner, trialAccount) = await TrialExtensionTests.StartTrialAsync(fixture.Checkout.Trial);
        var trialTermId = (Guid)(await fixture.ScalarAsync(
            $"SELECT term_id FROM public.trial_history WHERE account_id = '{trialAccount:D}' AND shop_id = '{trialOwner.ShopId:D}'"))!;
        var origTrialEnd = await UtcScalarAsync(
            fixture,
            $"SELECT ends_at FROM public.trial_history WHERE term_id = '{trialTermId:D}'");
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

        var ext2End = origTrialEnd.AddDays(10);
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

        // 5. Pending capacity: seed scheduled reduction first (PrepareAsync drains outbox), then fund capacity increase last
        //    so its capacity_increases row stays Pending until inspected.
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Checkout.Delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        fixture.At(CapacityIncreaseQuoteTests.January31);
        var (redPkg, redTerm) = await SlotAssignmentTests.PrepareAsync(fixture);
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

        var (capPkg, capTerm) = await SlotAssignmentTests.PrepareAsync(fixture);
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Checkout.Delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
        var (applyPkg, applyTerm) = await SlotAssignmentTests.PrepareAsync(fixture);

        var paidThrough = await UtcScalarAsync(
            fixture,
            $"SELECT ends_at FROM public.subscription_coverage_terms WHERE term_id = '{capTerm:D}'");
        var increaseQuote = await PaidCapacityIncreaseTests.IncreaseSeatsAsync(fixture, capPkg, capTerm, paidThrough, capacity: 4);
        var increaseAttempt = await StartPaymentAsync(capPkg, increaseQuote);
        await PostAsync(capPkg.Payer.Client, CapturePath(increaseQuote, increaseAttempt), new { outcome = "Captured" });
        AssertStatus(await VerifyAsync(capPkg.Payer.Client, increaseQuote, increaseAttempt), "Verified", "Pending", "NotApplicable");

        var applyEnd = await UtcScalarAsync(
            fixture,
            $"SELECT ends_at FROM public.subscription_coverage_terms WHERE term_id = '{applyTerm:D}'");
        var applyQuote = await PaidCapacityIncreaseTests.IncreaseSeatsAsync(fixture, applyPkg, applyTerm, applyEnd, capacity: 4);
        var applyAttempt = await StartPaymentAsync(applyPkg, applyQuote);
        await PostAsync(applyPkg.Payer.Client, CapturePath(applyQuote, applyAttempt), new { outcome = "Captured" });
        AssertStatus(await VerifyAsync(applyPkg.Payer.Client, applyQuote, applyAttempt), "Verified", "Pending", "NotApplicable");

        // Now sign in distinct role readers for the assertions.
        var delivery = fixture.Checkout.Delivery;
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

        // Verify CourtesyBridge de-duplicates complimentary_grants and honors [startsAt, endsAt) + endingWithinMinutes.
        fixture.At(bridgeStartsAt - Microsecond);
        Assert.Empty(Items(
            await ReadAttentionAsync(manager, $"{Route}?accountId={pkgA.Account:D}&kind=EndingException"),
            "EndingException"));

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

        // At exact expiry instant (t == endsAt), active exceptions drop out (< endsAt).
        fixture.At(bridgeEndsAt);
        Assert.Empty(Items(
            await ReadAttentionAsync(manager, $"{Route}?accountId={pkgA.Account:D}&kind=EndingException"),
            "EndingException"));
        Assert.Empty(Items(
            await ReadAttentionAsync(manager, $"{Route}?accountId={pkgB.Account:D}&kind=EndingException"),
            "EndingException"));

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
