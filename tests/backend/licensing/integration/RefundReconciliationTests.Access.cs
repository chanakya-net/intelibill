using System.Net;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.RefundApprovalTests;

namespace Intelibill.Licensing.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed partial class RefundReconciliationTests
#pragma warning restore CA1506
{
    private static async Task<(long Revision, DateTime AccessEndsAt)> ReadMerchantLicenseStateAsync(
        NpgsqlConnectionStringBuilder merchantDb, Guid shopId)
    {
        await using var conn = new NpgsqlConnection(merchantDb.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            SELECT revision, access_ends_at FROM public.shop_license_states WHERE shop_id = $1
            """, conn);
        cmd.Parameters.AddWithValue(shopId);
        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetInt64(0), reader.GetDateTime(1));
    }

    [Fact]
    public async Task OutOfOrderSettlementsKeepOneEffectiveBoundary()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var (package, first, confirmation, order) = await RequestedAsync(fixture, 6000);
        var second = await RequestRefundAsync(package, order, confirmation, 6000);
        using var finance = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        await ApproveEndAsync(finance, package.Account, first, Instant.AddDays(4));
        var path = RequestPath(package.Account, first) + "/simulator";
        using var pending = await ComplimentaryGrantFixture.PostAsync(finance, path, new { outcome = "Pending" });
        Assert.Equal(HttpStatusCode.OK, pending.StatusCode);
        await PumpRefundsAsync(fixture);
        await ApproveEndAsync(finance, package.Account, second, Instant.AddDays(3));
        await PumpRefundsAsync(fixture);
        var snapshots = await fixture.CountAsync("entitlement_snapshots");
        using var done = await ComplimentaryGrantFixture.PostAsync(finance, path, new { outcome = "Processed" });
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        await PumpRefundsAsync(fixture);
        Assert.Equal(2L, await fixture.CountAsync("refund_work", "state='Confirmed'"));
        Assert.Equal(1L, await fixture.CountAsync("refund_applications", "disposition='NeedsReview'"));
        Assert.Equal(1L, await fixture.CountAsync("refund_applications", "disposition='Applied'"));
        Assert.Equal(snapshots, await fixture.CountAsync("entitlement_snapshots"));
        var term = await SubscriptionRenewalFixture.ShopTermAsync(package, package.Shops[0]);
        Assert.Equal(Instant.AddDays(3), term.GetProperty("accessEndsAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task ConfirmedRefundLeavesReviewedAccessPendingWhenTheTermHasSinceRenewed()
    {
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant);
        var (package, request, _, _) = await RequestedAsync(fixture, 6000);
        var original = await SubscriptionRenewalFixture.ShopTermAsync(package, package.Shops[0]);
        var term = original.GetProperty("termId").GetGuid();
        using var finance = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        await ApproveEndAsync(finance, package.Account, request, Instant.AddDays(3));
        await SubscriptionRenewalFixture.RenewAsync(package, term, "Month");
        await RefundRequestTests.DrainAsync(fixture);
        var renewed = await SubscriptionRenewalFixture.ShopTermAsync(package, package.Shops[0]);
        var snapshots = await fixture.CountAsync("entitlement_snapshots");
        await PumpRefundsAsync(fixture);
        Assert.Equal(1L, await fixture.CountAsync("refund_work", "state='Confirmed'"));
        Assert.Equal(1L, await fixture.CountAsync("refund_applications", "disposition='NeedsReview'"));
        Assert.Equal(snapshots, await fixture.CountAsync("entitlement_snapshots"));
        var after = await SubscriptionRenewalFixture.ShopTermAsync(package, package.Shops[0]);
        Assert.Equal(renewed.GetProperty("paidThrough").GetDateTimeOffset(), after.GetProperty("paidThrough").GetDateTimeOffset());
    }

    [Fact]
    public async Task HostedWorkerConsumesOneCommittedSend()
    {
        var settings = new Dictionary<string, string?>(SimulatorPurchaseFixture.SimulatorSettings)
        {
            ["Payments:ReconcileInBackground"] = "true",
        };
        await using var fixture = await RefundApprovalTests.StartAsync(database, Instant, settings);
        var (package, request, _, _) = await RequestedAsync(fixture, 6000);
        using var finance = await ManualPaymentTests.SignInBillingAsync(fixture.Checkout);
        await ApproveEndAsync(finance, package.Account, request, Instant.AddDays(3));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (await fixture.CountAsync("refund_work", "state='Confirmed'") == 0)
        {
            await Task.Delay(100, deadline.Token);
        }

        Assert.Equal(1L, await fixture.CountAsync("refund_sends"));
        Assert.Equal(1L, await fixture.CountAsync("refund_applications"));
    }

    private static async Task ApproveEndAsync(SessionRefreshCookieBrowser finance, Guid account, Guid request, DateTimeOffset end)
    {
        var preview = await PreviewAsync(finance, account, request, 4500, "EndAt", end);
        await ReadAsync(await ApproveAsync(finance, account, request, Command(preview, 4500, "EndAt", end)),
            HttpStatusCode.Created);
    }
}
