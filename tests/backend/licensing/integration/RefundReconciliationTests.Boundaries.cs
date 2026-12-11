using System.Net;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;
using static Intelibill.Licensing.Integration.Tests.RefundApprovalTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class RefundReconciliationTests
{
    [Theory]
    [InlineData("EndAt", 0)]
    [InlineData("TermAdjustment", 7)]
    public async Task ConfirmationWithSubMicrosecondClockDeliversApprovedBoundaryOnce(string treatment, int graceDays)
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var (package, request, _, _) = await RequestedAsync(fixture, 6000);
        await RefundRequestTests.DrainAsync(fixture);
        using var finance = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        var boundary = Instant.AddDays(3);
        var expectedAccess = boundary.AddDays(graceDays);
        var preview = await PreviewAsync(finance, package.Account, request, 4500, treatment, boundary);
        await ReadAsync(await ApproveAsync(finance, package.Account, request, Command(preview, 4500, treatment, boundary)),
            HttpStatusCode.Created);

        var unaligned = Instant.AddMinutes(1).AddTicks(1);
        var normalized = Instant.AddMinutes(1);
        fixture.At(unaligned);
        await PumpRefundsAsync(fixture);
        await RefundRequestTests.DrainAsync(fixture);

        Assert.Equal(1L, await fixture.CountAsync("refund_work", "state='Confirmed'"));
        Assert.Equal(1L, await fixture.CountAsync("refund_applications", "disposition='Applied'"));
        Assert.Equal(0L, await fixture.CountAsync("entitlement_outbox", "status IN ('NeedsReview','DeadLetter')"));
        Assert.Equal(normalized.UtcDateTime, (DateTime)(await fixture.ScalarAsync(
            "SELECT observed_at FROM public.refund_observations WHERE outcome='Confirmed'"))!);
        Assert.Equal(normalized.UtcDateTime, (DateTime)(await fixture.ScalarAsync(
            "SELECT observed_at FROM public.refund_applications"))!);

        var delivery = fixture.Checkout.Delivery;
        foreach (var shop in package.Shops)
        {
            var snapshot = await delivery.LatestSnapshotAsync(shop.ShopId);
            Assert.True(snapshot.Shop!.IsValid());
            Assert.Equal(normalized, snapshot.Shop.UpstreamVerifiedAt);
            Assert.Equal(expectedAccess, snapshot.Shop.AccessEndsAt);
            await AssertMerchantDeadlineAndAckAsync(fixture, shop.ShopId, snapshot, expectedAccess);

            // Replay the signed snapshot and drain acknowledgements: deadline, revision and application remain single.
            var (http, ack) = await delivery.SendAsync(snapshot);
            using (http)
            {
                Assert.True(http.IsSuccessStatusCode, $"{(int)http.StatusCode}");
            }

            Assert.Equal("Applied", ack!.Outcome);
            await RefundRequestTests.DrainAsync(fixture);
            await AssertMerchantDeadlineAndAckAsync(fixture, shop.ShopId, snapshot, expectedAccess);
        }
        await PumpRefundsAsync(fixture);
        Assert.Equal(1L, await fixture.CountAsync("refund_applications"));
    }

    [Fact]
    public async Task InterveningPaidCapacityIncreaseMovesDelayedRefundAccessToNeedsReview()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var (package, request, _, _) = await RequestedAsync(fixture, 6000);
        await RefundRequestTests.DrainAsync(fixture);
        var original = await ShopTermAsync(package, package.Shops[0]);
        var term = original.GetProperty("termId").GetGuid();
        var originalPaid = original.GetProperty("paidThrough").GetDateTimeOffset();
        var originalAccess = original.GetProperty("accessEndsAt").GetDateTimeOffset();

        using var finance = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        await ApproveEndAsync(finance, package.Account, request, Instant.AddDays(3));

        await ApplySeatIncreaseAsync(fixture, package, term, originalPaid);
        var snapshotsBefore = await fixture.CountAsync("entitlement_snapshots");

        await PumpRefundsAsync(fixture);
        await RefundRequestTests.DrainAsync(fixture);
        using var recheck = await ComplimentaryGrantFixture.PostAsync(
            finance,
            RequestPath(package.Account, request) + "/reconcile",
            new { });
        Assert.Equal(HttpStatusCode.OK, recheck.StatusCode);
        await PumpRefundsAsync(fixture);
        await RefundRequestTests.DrainAsync(fixture);

        Assert.Equal(1L, await fixture.CountAsync("refund_work", "state='Confirmed'"));
        Assert.Equal(1L, await fixture.CountAsync("refund_sends"));
        Assert.Equal(1L, await fixture.CountAsync("refund_applications", "disposition='NeedsReview'"));
        Assert.Equal(0L, await fixture.CountAsync("refund_applications", "disposition='Applied'"));
        Assert.Equal(snapshotsBefore, await fixture.CountAsync("entitlement_snapshots"));

        var outcome = await MerchantOutcomeAsync(package);
        Assert.Equal("Confirmed", outcome.GetProperty("status").GetString());
        Assert.Equal("NeedsReview", outcome.GetProperty("accessDisposition").GetString());
        foreach (var shop in package.Shops)
        {
            var after = await ShopTermAsync(package, shop);
            Assert.Equal(originalPaid, after.GetProperty("paidThrough").GetDateTimeOffset());
            Assert.Equal(originalAccess, after.GetProperty("accessEndsAt").GetDateTimeOffset());
            Assert.Equal(originalAccess.UtcDateTime, (DateTime)(await fixture.Checkout.Delivery.MerchantScalarAsync(
                $"SELECT access_ends_at FROM public.shop_license_states WHERE shop_id='{shop.ShopId:D}'"))!);
        }
    }

    [Fact]
    public async Task PaidCapacityIncreaseInvalidatesEndAtPreviewBeforeReservation()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var (package, request, _, _) = await RequestedAsync(fixture, 6000);
        await RefundRequestTests.DrainAsync(fixture);
        var original = await ShopTermAsync(package, package.Shops[0]);
        var term = original.GetProperty("termId").GetGuid();
        var originalPaid = original.GetProperty("paidThrough").GetDateTimeOffset();

        var originalDeadline = original.GetProperty("accessEndsAt").GetDateTimeOffset();
        using var finance = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        var boundary = Instant.AddDays(3);
        var stale = Command(await PreviewAsync(finance, package.Account, request, 4500, "EndAt", boundary),
            4500, "EndAt", boundary);
        await ApplySeatIncreaseAsync(fixture, package, term, originalPaid);
        await AssertCodeAsync(await ApproveAsync(finance, package.Account, request, stale),
            HttpStatusCode.Conflict, "Refund.PreviewStale");
        Assert.Equal(0L, await fixture.CountAsync("refund_approvals"));
        Assert.Equal(0L, await fixture.CountAsync("refund_attempts"));
        foreach (var shop in package.Shops)
        {
            Assert.Equal(originalDeadline.UtcDateTime,
                (await ReadMerchantLicenseStateAsync(fixture.Checkout.Delivery.MerchantDb, shop.ShopId)).AccessEndsAt);
        }

        var refreshed = Command(await PreviewAsync(finance, package.Account, request, 4500, "EndAt", boundary),
            4500, "EndAt", boundary);
        var approved = await ReadAsync(await ApproveAsync(finance, package.Account, request, refreshed), HttpStatusCode.Created);
        Assert.Equal(1L, await fixture.CountAsync("refund_attempts", $"""
            capacity_revision > 0 AND capacity_revision=(SELECT max(target_revision) FROM capacity_increases
                WHERE term_id='{term}' AND state='Applied')
            """));
        var replay = await ReadAsync(await ApproveAsync(finance, package.Account, request, refreshed), HttpStatusCode.OK);
        Assert.Equal(approved.GetProperty("reservationId").GetGuid(), replay.GetProperty("reservationId").GetGuid());

        await PumpRefundsAsync(fixture);
        await RefundRequestTests.DrainAsync(fixture);

        Assert.Equal(1L, await fixture.CountAsync("refund_work", "state='Confirmed'"));
        Assert.Equal(1L, await fixture.CountAsync("refund_applications", "disposition='Applied'"));
        Assert.Equal(1L, await fixture.CountAsync("refund_sends"));
        foreach (var shop in package.Shops)
        {
            Assert.Equal(boundary, (await ShopTermAsync(package, shop)).GetProperty("accessEndsAt").GetDateTimeOffset());
            Assert.Equal(boundary.UtcDateTime, (DateTime)(await fixture.Checkout.Delivery.MerchantScalarAsync(
                $"SELECT access_ends_at FROM public.shop_license_states WHERE shop_id='{shop.ShopId:D}'"))!);
        }
    }

    private static async Task ApplySeatIncreaseAsync(SubscriptionRenewalFixture fixture, Package package, Guid term, DateTimeOffset end)
    {
        var delivery = fixture.Checkout.Delivery;
        var increase = await PaidCapacityIncreaseTests.IncreaseSeatsAsync(fixture, package, term, end);
        await delivery.ScanAsync(true);
        await RefundRequestTests.DrainAsync(fixture);
        await PayAsync(package, increase);
        await RefundRequestTests.DrainAsync(fixture);
        await RefundRequestTests.DrainAsync(fixture);
        Assert.Equal(1L, await fixture.CountAsync("capacity_increases", $"term_id='{term:D}' AND state='Applied'"));
    }

    private static async Task AssertMerchantDeadlineAndAckAsync(SubscriptionRenewalFixture fixture, Guid shopId,
        EntitlementSnapshotV1 snapshot, DateTimeOffset expectedAccess)
    {
        var delivery = fixture.Checkout.Delivery;
        Assert.Equal(expectedAccess.UtcDateTime, (DateTime)(await delivery.MerchantScalarAsync(
            $"SELECT access_ends_at FROM public.shop_license_states WHERE shop_id='{shopId:D}'"))!);
        Assert.Equal(snapshot.Shop!.Revision, (long)(await delivery.MerchantScalarAsync(
            $"SELECT revision FROM public.shop_license_states WHERE shop_id='{shopId:D}'"))!);
        Assert.Equal(snapshot.Shop.Revision, (long)(await fixture.ScalarAsync(
            $"SELECT max(shop_revision) FROM public.applied_entitlement_shop_receipts WHERE shop_id='{shopId:D}'"))!);
    }
}
