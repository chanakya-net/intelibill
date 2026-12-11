using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class AccessTimelineTests
{
    private const string Till = "access-timeline front counter";

    [Fact]
    public async Task ReceiptAndPermitKeepIndependentRevisionAndTime()
    {
        await using var run = await StartPermitRunAsync();
        using var platform = await SignInPlatformAsync(run.Fixture);
        using var manager = await SignInRoleAsync(
            run.Fixture,
            platform,
            "licensing-manager",
            "access-timeline-receipt-manager@example.test");
        using var security = await SignInRoleAsync(
            run.Fixture,
            platform,
            "security-administrator",
            "access-timeline-receipt-security@example.test");

        var queued = (await ShopAsync(manager, run.Account)).GetProperty("propagation");
        Assert.Equal(("Pending", "AwaitingAcknowledgement"),
            (queued.GetProperty("state").GetString(), queued.GetProperty("delivery").GetString()));
        Assert.Equal(JsonValueKind.Null, queued.GetProperty("merchantAppliedAt").ValueKind);
        await run.DeliverAsync();
        var applied = (await ShopAsync(manager, run.Account)).GetProperty("propagation");
        Assert.Equal("Applied", applied.GetProperty("state").GetString());
        Assert.Equal(Revisions(queued, "desired"), Revisions(applied, "acknowledged"));
        var receivedAt = applied.GetProperty("merchantAppliedAt").GetDateTimeOffset();

        var permit = await run.IssuePermitAsync(Till);
        var syncedAt = permit.NotBefore.AddHours(1).AddTicks(1230);
        run.MerchantClock.Now = run.Clock.Now = syncedAt;
        await run.SyncAsync(Till);
        await run.DeliverAsync();
        await AssertPermitAsync(manager, run, permit, outstanding: 1, synchronized: syncedAt);

        var restriction = await RestrictionReleaseTests.SuspendAsync(
            security,
            $"/api/admin/accounts/{run.Account:D}/restrictions",
            "Account",
            null);
        var row = Single(await ItemsAsync(security, TimelinePath(run.Account)), "SuspensionRecorded", restriction);
        var decision = Assert.Single(row.GetProperty("receipts").EnumerateArray());
        Assert.Equal((run.Owner.ShopId, "Pending"), (decision.GetProperty("shopId").GetGuid(), decision.GetProperty("state").GetString()));
        var shop = await ShopAsync(security, run.Account);
        var pending = shop.GetProperty("propagation");
        Assert.Equal("Pending", pending.GetProperty("state").GetString());
        Assert.True(pending.GetProperty("desiredAccountRevision").GetInt64() > applied.GetProperty("desiredAccountRevision").GetInt64());
        // The last acknowledged heads and receipt time stay until the merchant confirms the newer target.
        Assert.Equal(Revisions(applied, "acknowledged"), Revisions(pending, "acknowledged"));
        Assert.Equal(receivedAt, pending.GetProperty("merchantAppliedAt").GetDateTimeOffset());
        Assert.False(shop.TryGetProperty("access", out _));
        Assert.Equal(restriction, Assert.Single(shop.GetProperty("restrictions").EnumerateArray().Concat(
            (await ReadAsync(await security.SendAsync(HttpMethod.Get, OverviewPath(run.Account))))
                .GetProperty("account").GetProperty("restrictions").EnumerateArray())).GetProperty("id").GetGuid());
        // A disconnected device keeps its earlier permit: suspension saved is not suspension received.
        await AssertPermitAsync(security, run, permit, outstanding: 1, synchronized: null);

        await run.Fixture.DrainAsync(source: true);
        await run.DeliverAsync();
        var delivered = Single(await ItemsAsync(security, TimelinePath(run.Account)), "SuspensionRecorded", restriction);
        var receipt = Assert.Single(delivered.GetProperty("receipts").EnumerateArray());
        Assert.Equal(decision.GetProperty("affiliationId").GetGuid(), receipt.GetProperty("affiliationId").GetGuid());
        Assert.Equal("Acknowledged", receipt.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.String, receipt.GetProperty("appliedAt").ValueKind);
        run.Clock.Now = permit.ValidUntil;
        await AssertPermitAsync(manager, run, permit, outstanding: 0, synchronized: null);
        await AssertLicensingOnlyAsync(run, manager, security);
    }

    private static async Task AssertPermitAsync(
        SessionRefreshCookieBrowser admin,
        DevicePermitObservationTests.Run run,
        DevicePermitObservationTests.Permit permit,
        int outstanding, DateTimeOffset? synchronized)
    {
        run.Clock.Now = outstanding == 0 ? run.Clock.Now : permit.ValidUntil - Microsecond;
        var overview = await ReadAsync(await admin.SendAsync(HttpMethod.Get, OverviewPath(run.Account)));
        var devices = Assert.Single(overview.GetProperty("items").EnumerateArray()).GetProperty("devices");
        Assert.Equal(run.Clock.Now, overview.GetProperty("evaluatedAt").GetDateTimeOffset());
        Assert.Equal((1, outstanding), (devices.GetProperty("devices").GetInt32(), devices.GetProperty("outstandingPermits").GetInt32()));
        Assert.Equal(permit.ValidUntil, devices.GetProperty("knownPermitEnd").GetDateTimeOffset());
        Assert.Equal(permit.NotBefore, devices.GetProperty("lastPermitIssuedAt").GetDateTimeOffset());
        Assert.Equal("Unknown", devices.GetProperty("disconnectedQueues").GetString());
        Assert.True(devices.GetProperty("shopRevision").GetInt64() > 0);
        Assert.Equal(JsonValueKind.String, devices.GetProperty("authorityVerifiedAt").ValueKind);
        if (synchronized is { } at)
        {
            Assert.Equal(at, devices.GetProperty("lastSynchronizedAt").GetDateTimeOffset());
        }
    }

    /// <summary>Both reporting reads complete without any request reaching the merchant service.</summary>
    private static async Task AssertLicensingOnlyAsync(DevicePermitObservationTests.Run run, params SessionRefreshCookieBrowser[] admins)
    {
        var before = run.Fixture.MerchantTraffic.Count;
        foreach (var admin in admins)
        {
            foreach (var path in new[]
                     { OverviewPath(run.Account), TimelinePath(run.Account), OverviewPath(run.Account, run.Owner.ShopId) })
            {
                await ReadAsync(await admin.SendAsync(HttpMethod.Get, path));
            }
        }

        Assert.Equal(before, run.Fixture.MerchantTraffic.Count);
    }

    private static (long Account, long Shop) Revisions(JsonElement sync, string prefix) =>
        (sync.GetProperty(prefix + "AccountRevision").GetInt64(), sync.GetProperty(prefix + "ShopRevision").GetInt64());

    private static async Task<JsonElement> ShopAsync(SessionRefreshCookieBrowser admin, Guid account) =>
        Assert.Single((await ReadAsync(await admin.SendAsync(HttpMethod.Get, OverviewPath(account))))
            .GetProperty("items").EnumerateArray());

    private async Task<DevicePermitObservationTests.Run> StartPermitRunAsync()
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        var clock = new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() };
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var fixture = await EntitlementDeliveryFixture.StartAsync(database, businessClock: clock, countAllTraffic: true,
            merchantExtras: new Dictionary<string, string?>
            {
                ["OfflineLicensePermit:LocalKeyId"] = "access-timeline-permit",
                ["OfflineLicensePermit:LocalPrivateKeyPem"] = key.ExportPkcs8PrivateKeyPem(),
            });
#pragma warning restore CA2000
        var (owner, account) = await DevicePermitObservationTests.Run.OpenShopAsync(fixture, clock.Now);
        return new(fixture, clock, owner, account);
    }
}
