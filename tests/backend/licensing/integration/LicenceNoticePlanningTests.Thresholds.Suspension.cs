using System.Net;
using System.Net.Http.Json;
using Intelibill.Domain.Enums;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Shared.Contracts.V1;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class LicenceNoticePlanningTests
{
    private static async Task VerifySuspensionProjectionAsync(
        DateTimeOffset jan31,
        SubscriptionRenewalFixture paid,
        SessionRefreshCookieBrowser secAdmin)
    {
        // Case 1: 1 of 2 shops suspended BEFORE initial planning -> partial qualifier, active shop still planned, no duplicates on release.
        var prePkg = await paid.PackageAsync(2, ["Suspended North", "Active South"]);
        var (_, preTerm) = await PurchaseAsync(prePkg, "Month");
        await RefundRequestTests.DrainAsync(paid);
        var preRestrictionId = await RestrictionReleaseTests.SuspendAsync(
            secAdmin, $"/api/admin/accounts/{prePkg.Account:D}/restrictions", "Shop", prePkg.Shops[0].ShopId);
        await RunPlannerPassAsync(paid.Hosts.Licensing.Services);

        paid.At(Utc("2028-02-22T04:30:00Z"));
        var preCommercial = await prePkg.Payer.Client.GetFromJsonAsync<AccountLicenseNoticesV1>(
            $"/api/billing/accounts/{prePkg.Account:D}/notices");
        var preItem = Assert.Single(preCommercial!.Notices);
        Assert.True(preItem.PaymentDoesNotLiftSuspension);
        Assert.Equal(LicenseNoticesV1.GuidancePaidRenewalPartialSuspension, preItem.GuidanceCode);
        Assert.Equal(1, preItem.SuspendedShopCount);
        Assert.Single(
            (await prePkg.Shops[
                1].Client.GetFromJsonAsync<ShopLicenseNoticesV1>($"/api/licensing/shops/{prePkg.Shops[1].ShopId:D}/notices"))!.Notices);
        Assert.Equal(
            5,
            (await ReadScheduledThresholdsAsync(
                paid.Hosts.LicensingOwner,
                prePkg.Account,
                LicenseNoticesV1.ScopeAccount,
                $"user:{prePkg.Payer.UserId:D}",
                preTerm)).Length);

        // Case 2: 1 of 2 shops suspended AFTER initial planning -> live projection flips safe, release restores normal, still 5
        // semantic jobs!
        paid.At(jan31);
        var postPkg = await paid.PackageAsync(2, ["Post North", "Post South"]);
        var (_, postTerm) = await PurchaseAsync(postPkg, "Month");
        await RefundRequestTests.DrainAsync(paid);
        await RunPlannerPassAsync(paid.Hosts.Licensing.Services);
        var postRestrictionId = await RestrictionReleaseTests.SuspendAsync(
            secAdmin, $"/api/admin/accounts/{postPkg.Account:D}/restrictions", "Shop", postPkg.Shops[0].ShopId);
        await RunPlannerPassAsync(paid.Hosts.Licensing.Services);

        paid.At(Utc("2028-02-22T04:30:00Z"));
        var duringSusp = Assert.Single(
            (await postPkg.Payer.Client.GetFromJsonAsync<AccountLicenseNoticesV1>(
                $"/api/billing/accounts/{postPkg.Account:D}/notices"))!.Notices);
        Assert.True(duringSusp.PaymentDoesNotLiftSuspension);
        Assert.Equal(LicenseNoticesV1.GuidancePaidRenewalPartialSuspension, duringSusp.GuidanceCode);

        await ReleaseRestrictionAsync(secAdmin, postPkg.Account, postRestrictionId);
        await ReleaseRestrictionAsync(secAdmin, prePkg.Account, preRestrictionId);
        await RunPlannerPassAsync(paid.Hosts.Licensing.Services);
        var afterRelease = Assert.Single(
            (await postPkg.Payer.Client.GetFromJsonAsync<AccountLicenseNoticesV1>(
                $"/api/billing/accounts/{postPkg.Account:D}/notices"))!.Notices);
        Assert.False(afterRelease.PaymentDoesNotLiftSuspension);
        Assert.Equal(LicenseNoticesV1.GuidancePaidRenewalDue, afterRelease.GuidanceCode);
        Assert.Equal(
            5,
            (await ReadScheduledThresholdsAsync(
                paid.Hosts.LicensingOwner,
                postPkg.Account,
                LicenseNoticesV1.ScopeAccount,
                $"user:{postPkg.Payer.UserId:D}",
                postTerm)).Length);
        Assert.Equal(
            5,
            (await ReadScheduledThresholdsAsync(
                paid.Hosts.LicensingOwner,
                prePkg.Account,
                LicenseNoticesV1.ScopeAccount,
                $"user:{prePkg.Payer.UserId:D}",
                preTerm)).Length);
    }

    [Fact]
    public async Task GraceExpiryRecoversLiveGuidanceAfterFullSuspension()
    {
        await using var paid = await SubscriptionRenewalFixture.StartAsync(database, CapacityIncreaseQuoteTests.January31);
        using var owner = await paid.Checkout.Trial.Catalogue.SignInOwnerAsync();
        using var secAdmin = await SignInAdminWithAsync(
            paid.Checkout.Trial.Catalogue, owner, "licence-notice-planning.full@example.test", "security-administrator");
        var fullPkg = await paid.PackageAsync(1, ["Full Suspended"]);
        var (_, fullTerm) = await PurchaseAsync(fullPkg, "Month");
        await RefundRequestTests.DrainAsync(paid);
        var fullId = await RestrictionReleaseTests.SuspendAsync(
            secAdmin,
            $"/api/admin/accounts/{fullPkg.Account:D}/restrictions",
            "Account",
            null);
        await RunPlannerPassAsync(paid.Hosts.Licensing.Services);
        Assert.Equal(
            [(LicenseNoticesV1.ThresholdGraceExpiry, Utc("2028-03-07T04:30:00Z"))],
            await ReadScheduledThresholdsAsync(
                paid.Hosts.LicensingOwner,
                fullPkg.Account,
                LicenseNoticesV1.ScopeAccount,
                $"user:{fullPkg.Payer.UserId:D}",
                fullTerm));
        paid.At(Utc("2028-03-07T04:30:00Z"));
        await AssertRestrictionGuidanceAsync(fullPkg.Payer, fullPkg.Shops[0], fullPkg.Account, "SuspendedNoPaymentLift", true);
        await ReleaseRestrictionAsync(secAdmin, fullPkg.Account, fullId);
        await AssertRestrictionGuidanceAsync(fullPkg.Payer, fullPkg.Shops[0], fullPkg.Account, "AccessExpired", false);
        Assert.Equal(2L, await CountJobsForAccountAsync(paid.Hosts.LicensingOwner, fullPkg.Account));
    }

    private static void AssertCoincidentGraceAndHandoffPolicy(DateTimeOffset jan31)
    {
        var anchor = new BillingAnchor(
            new DateTime(2028, 1, 31, 10, 0, 0, DateTimeKind.Unspecified),
            BillingCalendar.Zone,
            BillingPeriod.Month);
        var oneDayGraceFacts = new SubscriptionAccessFacts(
            jan31, Utc("2028-02-29T04:30:00Z"), TermEvidenceState.Complete, SubscriptionBasis.Paid,
            anchor, 0, RefundBoundary: new RefundAccessBoundary(jan31.AddDays(2), jan31.AddDays(3)));
        Assert.Equal(
            [
                (LicenseNoticesV1.ThresholdPaidMinus1Day, jan31.AddDays(1)),
                (LicenseNoticesV1.ThresholdGraceStart, jan31.AddDays(2)),
                (LicenseNoticesV1.ThresholdGraceExpiry, jan31.AddDays(3)),
            ],
            NotificationSchedulePolicy.PlanThresholds(oneDayGraceFacts, jan31, false, false).Select(i => (i.Threshold, i.DueAt)).ToArray());

        var handoffFacts = new SubscriptionAccessFacts(
            jan31, Utc("2028-02-29T04:30:00Z"), TermEvidenceState.Complete, SubscriptionBasis.Paid,
            anchor, 0, HandoffEndsAt: Utc("2028-02-10T04:30:00Z"));
        Assert.Equal(
            [
                (LicenseNoticesV1.ThresholdPaidMinus7Days, Utc("2028-02-03T04:30:00Z")),
                (LicenseNoticesV1.ThresholdPaidMinus1Day, Utc("2028-02-09T04:30:00Z")),
            ],
            NotificationSchedulePolicy.PlanThresholds(handoffFacts, jan31, false, false).Select(i => (i.Threshold, i.DueAt)).ToArray());
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task AssertCurrentThresholdBoundaryAsync(
        BillingDelegationClock clock,
        HttpClient payerClient,
        HttpClient shopClient,
        Guid accountId,
        Guid shopId,
        DateTimeOffset boundary,
        string? expectedBeforeThreshold,
        string expectedAtThreshold)
#pragma warning restore IB1004
    {
        clock.Now = boundary.AddTicks(-10);
        var beforeAcc = await payerClient.GetFromJsonAsync<AccountLicenseNoticesV1>($"/api/billing/accounts/{accountId:D}/notices");
        var beforeShop = await shopClient.GetFromJsonAsync<ShopLicenseNoticesV1>($"/api/licensing/shops/{shopId:D}/notices");
        AssertSingleOrEmptyThreshold(beforeAcc!.Notices.Select(n => n.Threshold).ToArray(), expectedBeforeThreshold);
        AssertSingleOrEmptyThreshold(beforeShop!.Notices.Select(n => n.Threshold).ToArray(), expectedBeforeThreshold);

        foreach (var instant in new[] { boundary, boundary.AddTicks(10) })
        {
            clock.Now = instant;
            var acc = await payerClient.GetFromJsonAsync<AccountLicenseNoticesV1>($"/api/billing/accounts/{accountId:D}/notices");
            var shop = await shopClient.GetFromJsonAsync<ShopLicenseNoticesV1>($"/api/licensing/shops/{shopId:D}/notices");
            Assert.Equal([expectedAtThreshold], acc!.Notices.Select(n => n.Threshold).ToArray());
            Assert.Equal([expectedAtThreshold], shop!.Notices.Select(n => n.Threshold).ToArray());
        }
    }

    private static void AssertSingleOrEmptyThreshold(string[] actual, string? expected)
    {
        if (expected is null)
        {
            Assert.Empty(actual);
        }
        else
        {
            Assert.Equal([expected], actual);
        }
    }

    internal static async Task<(string Threshold, DateTimeOffset DueAt)[]> ReadScheduledThresholdsAsync(
        NpgsqlConnectionStringBuilder settings,
        Guid accountId,
        string scopeKind,
        string recipientKey,
        Guid? sourceId = null)
    {
        await using var conn = new NpgsqlConnection(settings.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            SELECT threshold, due_at
            FROM public.notification_jobs
            WHERE account_id = $1
              AND scope_kind = $2
              AND recipient_key = $3
              AND ($4::uuid IS NULL OR source_id = $4::uuid)
            ORDER BY due_at ASC, threshold ASC
            """, conn);
        cmd.Parameters.AddWithValue(accountId);
        cmd.Parameters.AddWithValue(scopeKind);
        cmd.Parameters.AddWithValue(recipientKey);
        cmd.Parameters.AddWithValue((object?)sourceId ?? DBNull.Value);

        var list = new List<(string, DateTimeOffset)>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add((reader.GetString(0), reader.GetFieldValue<DateTimeOffset>(1)));
        }

        return [.. list];
    }

    internal static async Task<long> CountJobsForTermAsync(NpgsqlConnectionStringBuilder settings, Guid accountId, Guid sourceId) =>
        (long)(await LicensingPostgreSqlFixture.ReadScalarAsync(
            settings,
            $"SELECT count(*) FROM public.notification_jobs WHERE account_id = '{accountId:D}' AND source_id = '{sourceId:D}'"))!;

    internal static async Task<long> CountJobsForAccountAsync(NpgsqlConnectionStringBuilder settings, Guid accountId) =>
        (long)(await LicensingPostgreSqlFixture.ReadScalarAsync(
            settings,
            $"SELECT count(*) FROM public.notification_jobs WHERE account_id = '{accountId:D}'"))!;
}
