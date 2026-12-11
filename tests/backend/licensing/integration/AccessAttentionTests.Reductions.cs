using static Intelibill.Licensing.Integration.Tests.SimulatorPurchaseFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class AccessAttentionTests
{
    /// <summary>
    /// A funded scheduled reduction whose exact verified payment also has an undecided unmatched row is closed money in
    /// Finance Attention, so Billing is routed to the capacity workflow rather than ReviewUnmatchedMoney. A dead-lettered
    /// ReductionManifest page is visible for its own resolution generation and drops out once the schedule advances to
    /// a later generation instead of being relabelled with the newer generation.
    /// </summary>
    [Fact]
    public async Task EndingExceptionsAndCapacityOpenTheirOwningWorkflowAcrossReductionGenerations()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, CapacityIncreaseQuoteTests.January31);
        AlignCredentialClock(fixture.Checkout.Delivery);
        var (package, term) = await SlotAssignmentTests.PrepareAsync(fixture);
        var paidThrough = await UtcScalarAsync(
            fixture,
            $"SELECT ends_at FROM public.subscription_coverage_terms WHERE term_id = '{term:D}'");
        var targetPlan = await CapacityReductionTests.PublishReductionPlanAsync(
            fixture,
            "single-shop",
            "AccessAttention Generation Target",
            1,
            2,
            6000);
        var preview = await CapacityReductionTests.CreatePreviewAsync(package, term, targetPlan, 1, 3, 5, paidThrough);
        var schedule = await CapacityReductionTests.ScheduleAsync(package, term, preview, [package.Shops[0].ShopId]);
        var order = await AcceptAsync(package, await CapacityReductionTests.CreateReductionOrderAsync(package, term, schedule));
        var attempt = await StartPaymentAsync(package, order);
        await PostAsync(package.Payer.Client, CapturePath(order, attempt), new { outcome = "Captured" });
        AssertStatus(await VerifyAsync(package.Payer.Client, order, attempt), "Verified", "Pending", "NotApplicable");
        await SeedUndecidedFundedCaseAsync(fixture, package.Account, attempt);

        var delivery = fixture.Checkout.Delivery;
        using var platform = await AccessTimelineTests.SignInPlatformAsync(delivery);
        using var billing = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "billing",
            "access-attention-gen-billing@example.test");
        using var manager = await AccessTimelineTests.SignInRoleAsync(
            delivery,
            platform,
            "licensing-manager",
            "access-attention-gen-manager@example.test");

        var funded = Assert.Single(Items(
            await ReadAttentionAsync(billing, $"{Route}?accountId={package.Account:D}&kind=PendingCapacity"),
            "PendingCapacity"));
        Assert.Equal("Funded", funded.GetProperty("status").GetString());
        AssertAction(funded, "InspectCapacity", accountId: package.Account, termId: term, focus: "capacity");

        // At paidThrough the durable scan queues the generation-1 manifest; hold it as a dead letter.
        fixture.At(paidThrough);
        await delivery.ScanAsync(source: true);
        var manifest = await DeadLetterManifestAsync(fixture, package.Account);
        var manifestPath = $"{Route}?accountId={package.Account:D}&kind=DeliveryDeadLetter";
        var deadLetter = Assert.Single(
            Items(await ReadAttentionAsync(manager, manifestPath), "DeliveryDeadLetter"),
            row => row.GetProperty("itemId").GetGuid() == manifest);
        Assert.Equal("ReductionCommandDelivery", deadLetter.GetProperty("subKind").GetString());
        Assert.Equal(1L, deadLetter.GetProperty("delivery").GetProperty("generation").GetInt64());

        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            UPDATE public.scheduled_capacity_reductions
            SET state = 'NeedsResolution', reason = 'ActiveMembersExceedAllowance', resolution_generation = 2
            WHERE account_id = '{package.Account:D}' AND schedule_id = '{schedule.ScheduleId:D}';
            """);
        var superseded = await ReadAttentionAsync(manager, manifestPath);
        Assert.DoesNotContain(
            Items(superseded, "DeliveryDeadLetter"),
            row => row.GetProperty("itemId").GetGuid() == manifest);
    }

    private static async Task SeedUndecidedFundedCaseAsync(SubscriptionRenewalFixture fixture, Guid account, Guid attempt)
    {
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            INSERT INTO public.unmatched_payments (
                case_id, account_id, order_id, attempt_id, classification,
                expected_amount_paise, expected_currency, observed_amount_paise, observed_currency,
                provider_id, receiving_account_id, environment, configuration_version,
                provider_payment_reference, observed_at, captured_at, created_at)
            SELECT
                gen_random_uuid(), v.account_id, v.order_id, v.attempt_id, 'DuplicateFunds',
                v.amount_paise, v.currency, v.amount_paise, v.currency,
                v.provider_id, v.provider_account_id, v.environment, v.configuration_version,
                v.provider_payment_reference, v.verified_at, v.captured_at, v.verified_at
            FROM public.verified_payments v
            WHERE v.account_id = '{account:D}' AND v.attempt_id = '{attempt:D}';
            """);
        Assert.Equal(1L, await fixture.CountAsync("unmatched_payments", $"attempt_id = '{attempt:D}'"));
    }

    private static async Task<Guid> DeadLetterManifestAsync(SubscriptionRenewalFixture fixture, Guid account)
    {
        var manifest = (Guid)(await fixture.ScalarAsync($"""
            SELECT o.event_id FROM public.entitlement_outbox o
            JOIN public.entitlement_messages m ON m.event_id = o.event_id AND m.kind = 'ReductionManifest'
            WHERE o.account_id = '{account:D}'
              AND (convert_from(m.payload, 'UTF8')::jsonb->>'generation')::bigint = 1
            ORDER BY o.event_id LIMIT 1
            """))!;
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            UPDATE public.entitlement_outbox
            SET status = 'DeadLetter', attempts = 12, last_failure = 'Unavailable', lease_token = NULL, lease_expires_at = NULL
            WHERE event_id = '{manifest:D}';
            """);
        return manifest;
    }
}
