using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// AccessAttention: access and delivery attention queue over licensing-owned facts. Real PostgreSQL, real merchant and
/// licensing APIs, fixed clocks, actual role gates, and signed loopback delivery.
/// </summary>
public sealed partial class AccessAttentionTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    internal const string Route = "/api/admin/attention/access";
    internal static readonly TimeSpan Microsecond = TimeSpan.FromMicroseconds(1);
    private const string Till = "access-attention front counter";

    /// <summary>
    /// Unacknowledged restriction/release decisions and stale ordinary snapshot heads stay visible without resetting
    /// age on retries or unrelated later heads, preserve exact ±1 us age and permit-end boundaries, render unavailable
    /// device observations explicitly, and clear on matching signed receipts without claiming disconnected device
    /// revocation.
    /// </summary>
    [Fact]
    public async Task StaleAcknowledgementPreservesDisconnectedPermit()
    {
        await using var run = await StartPermitRunAsync();
        using var platform = await AccessTimelineTests.SignInPlatformAsync(run.Fixture);
        using var security = await AccessTimelineTests.SignInRoleAsync(
            run.Fixture,
            platform,
            "security-administrator",
            "access-attention-stale-security@example.test");
        using var support = await AccessTimelineTests.SignInRoleAsync(
            run.Fixture,
            platform,
            "support",
            "access-attention-stale-support@example.test");
        using var manager = await AccessTimelineTests.SignInRoleAsync(
            run.Fixture,
            platform,
            "licensing-manager",
            "access-attention-stale-manager@example.test");

        await VerifyPendingAcknowledgementAsync(run, support);

        var permit = await run.IssuePermitAsync(Till);
        run.MerchantClock.Now = run.Clock.Now = permit.NotBefore.AddMinutes(10);
        await run.SyncAsync(Till);
        await run.DeliverAsync();

        // Save an account-scoped restriction and hold its merchant acknowledgement.
        var restrictionId = await RestrictionReleaseTests.SuspendAsync(
            security,
            $"/api/admin/accounts/{run.Account:D}/restrictions",
            "Account",
            null);
        var unacked = await ReadAttentionAsync(
            security,
            $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement");
        var restrictionAt = Assert.Single(Items(unacked, "StaleAcknowledgement")).GetProperty("sourceAt").GetDateTimeOffset();

        // Exact age cutoff boundary: 60 minutes ± 1 us.
        run.Clock.Now = restrictionAt.AddMinutes(60) - Microsecond;
        var beforeCutoff = await ReadAttentionAsync(
            security,
            $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement&ackAgeMinutes=60");
        Assert.Empty(Items(beforeCutoff, "StaleAcknowledgement"));

        run.Clock.Now = restrictionAt.AddMinutes(60);
        var atCutoff = await ReadAttentionAsync(
            security,
            $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement&ackAgeMinutes=60");
        var restrictionItem = Assert.Single(Items(atCutoff, "StaleAcknowledgement"));
        Assert.Equal("RestrictionPending", restrictionItem.GetProperty("subKind").GetString());
        Assert.Equal(restrictionId, restrictionItem.GetProperty("itemId").GetGuid());
        Assert.Equal(restrictionAt, restrictionItem.GetProperty("sourceAt").GetDateTimeOffset());
        // Account-scoped restriction action must omit shopId.
        AssertAction(
            restrictionItem,
            "InspectRestriction",
            accountId: run.Account,
            shopId: null);

        var freshness = restrictionItem.GetProperty("freshness");
        Assert.Equal("SavedPendingAcknowledgement", freshness.GetProperty("savedState").GetString());
        Assert.True(freshness.GetProperty("savedAccountRevision").GetInt64()
            > freshness.GetProperty("appliedAccountRevision").GetInt64());
        Assert.Equal(JsonValueKind.String, freshness.GetProperty("merchantAppliedAt").ValueKind);

        var permitMeta = restrictionItem.GetProperty("permit");
        Assert.Equal("Observed", permitMeta.GetProperty("observationState").GetString());
        Assert.Equal(1, permitMeta.GetProperty("devices").GetInt32());
        Assert.Equal(1, permitMeta.GetProperty("outstandingPermits").GetInt32());
        Assert.Equal(permit.ValidUntil, permitMeta.GetProperty("knownPermitEnd").GetDateTimeOffset());
        Assert.Equal("Unknown", permitMeta.GetProperty("disconnectedQueues").GetString());

        await VerifyPermitBoundaryAsync(run, security, manager, permit, restrictionId, restrictionAt);
    }

    private static async Task VerifyPendingAcknowledgementAsync(
        DevicePermitObservationTests.Run run,
        SessionRefreshCookieBrowser support)
    {
        var startNow = run.Clock.Now;

        // Shop 1 starts with a pending ordinary snapshot and zero device observations.
        var initial = await ReadAttentionAsync(support, $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement");
        var ordinaryItem = Assert.Single(Items(initial, "StaleAcknowledgement"));
        Assert.Equal("OrdinarySnapshotPending", ordinaryItem.GetProperty("subKind").GetString());
        Assert.Equal(run.Owner.ShopId, ordinaryItem.GetProperty("shopId").GetGuid());
        Assert.Equal("Unavailable", ordinaryItem.GetProperty("permit").GetProperty("observationState").GetString());
        Assert.Equal(0, ordinaryItem.GetProperty("permit").GetProperty("outstandingPermits").GetInt32());
        Assert.Equal("Unavailable", ordinaryItem.GetProperty("permit").GetProperty("disconnectedQueues").GetString());
        AssertAction(
            ordinaryItem,
            "InspectShopTimeline",
            accountId: run.Account,
            shopId: run.Owner.ShopId);

        // Retrying the outbox later must not reset the original ordinary snapshot age.
        var originalSavedAt = ordinaryItem.GetProperty("sourceAt").GetDateTimeOffset();
        await LicensingPostgreSqlFixture.ExecuteAsync(run.Fixture.Hosts.LicensingOwner, $"""
            UPDATE public.entitlement_outbox
            SET attempts = 3, last_failure = 'Unavailable', next_attempt_at = '{originalSavedAt:O}'::timestamptz
            WHERE account_id = '{run.Account:D}' AND shop_id = '{run.Owner.ShopId:D}';
            """);
        var afterRetry = await ReadAttentionAsync(support, $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement");
        Assert.Equal(originalSavedAt, Assert.Single(Items(afterRetry, "StaleAcknowledgement")).GetProperty("sourceAt").GetDateTimeOffset());

        // Deliver the initial snapshot and issue an offline device permit.
        run.Clock.Now = startNow;
        await run.DeliverAsync();
        var clearedOrdinary = await ReadAttentionAsync(support, $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement");
        Assert.Empty(Items(clearedOrdinary, "StaleAcknowledgement"));
    }

    private static async Task VerifyPermitBoundaryAsync(
        DevicePermitObservationTests.Run run,
        SessionRefreshCookieBrowser security,
        SessionRefreshCookieBrowser manager,
        DevicePermitObservationTests.Permit permit,
        Guid restrictionId,
        DateTimeOffset restrictionAt)
    {
        // Exact permit end boundary: validUntil - 1 us is outstanding (1); validUntil is no longer outstanding (0).
        run.Clock.Now = permit.ValidUntil - Microsecond;
        var permitBeforeEnd = Assert.Single(Items(
            await ReadAttentionAsync(security, $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement"),
            "StaleAcknowledgement"));
        Assert.Equal(1, permitBeforeEnd.GetProperty("permit").GetProperty("outstandingPermits").GetInt32());

        run.Clock.Now = permit.ValidUntil;
        var permitAtEnd = Assert.Single(Items(
            await ReadAttentionAsync(security, $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement"),
            "StaleAcknowledgement"));
        Assert.Equal(0, permitAtEnd.GetProperty("permit").GetProperty("outstandingPermits").GetInt32());

        // Licensing Manager has no Restrictions authority so must not receive RestrictionPending.
        var managerRead = await ReadAttentionAsync(manager, $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement");
        Assert.DoesNotContain(
            Items(managerRead, "StaleAcknowledgement"),
            row => row.GetProperty("subKind").GetString() == "RestrictionPending");

        // Deliver the restriction snapshot and signed merchant receipt -> clears RestrictionPending.
        run.Clock.Now = restrictionAt.AddMinutes(65);
        await run.Fixture.DrainAsync(source: true);
        await run.DeliverAsync();
        var afterAck = await ReadAttentionAsync(security, $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement");
        Assert.Empty(Items(afterAck, "StaleAcknowledgement"));

        // Release the restriction without acknowledging it -> ReleasePending appears with original release time.
        var released = await RestrictionReleaseTests.SubmitReleaseAsync(
            security,
            $"/api/admin/accounts/{run.Account:D}/restrictions/{restrictionId:D}/release");
        var releaseId = released.GetProperty("release").GetProperty("id").GetGuid();
        var releaseUnacked = Assert.Single(Items(
            await ReadAttentionAsync(security, $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement"),
            "StaleAcknowledgement"));
        var releaseAt = releaseUnacked.GetProperty("sourceAt").GetDateTimeOffset();
        run.Clock.Now = releaseAt.AddMinutes(60) - Microsecond;
        Assert.Empty(Items(
            await ReadAttentionAsync(
                security,
                $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement&ackAgeMinutes=60"),
            "StaleAcknowledgement"));
        run.Clock.Now = releaseAt.AddMinutes(60);
        var pendingRelease = Assert.Single(Items(
            await ReadAttentionAsync(
                security,
                $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement&ackAgeMinutes=60"),
            "StaleAcknowledgement"));
        Assert.Equal("ReleasePending", pendingRelease.GetProperty("subKind").GetString());
        Assert.Equal(releaseId, pendingRelease.GetProperty("itemId").GetGuid());
        Assert.Equal(releaseAt, pendingRelease.GetProperty("sourceAt").GetDateTimeOffset());
        AssertAction(pendingRelease, "InspectRestriction", accountId: run.Account, shopId: null);

        await run.Fixture.DrainAsync(source: true);
        await run.DeliverAsync();
        Assert.Empty(Items(
            await ReadAttentionAsync(security, $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement"),
            "StaleAcknowledgement"));
    }

    internal async Task<DevicePermitObservationTests.Run> StartPermitRunAsync()
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        var clock = new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() };
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var fixture = await EntitlementDeliveryFixture.StartAsync(
            database,
            businessClock: clock,
            countAllTraffic: true,
            merchantExtras: new Dictionary<string, string?>
            {
                ["OfflineLicensePermit:LocalKeyId"] = "access-attention-permit",
                ["OfflineLicensePermit:LocalPrivateKeyPem"] = key.ExportPkcs8PrivateKeyPem(),
            });
#pragma warning restore CA2000
        var (owner, account) = await DevicePermitObservationTests.Run.OpenShopAsync(fixture, clock.Now);
        AlignCredentialClock(fixture);
        return new(fixture, clock, owner, account);
    }

    internal static void AlignCredentialClock(EntitlementDeliveryFixture fixture)
    {
        var clock = fixture.Trial.Catalogue.Clock;
        SetCredentialTime(fixture.Hosts.LicensingOwner, clock.GetUtcNow());
        clock.Advanced += now => SetCredentialTime(fixture.Hosts.LicensingOwner, now);
    }

    internal static void SetCredentialTime(Npgsql.NpgsqlConnectionStringBuilder owner, DateTimeOffset now)
    {
        using var connection = new Npgsql.NpgsqlConnection(owner.ConnectionString);
        connection.Open();
        using var command = new Npgsql.NpgsqlCommand($"""
            CREATE OR REPLACE FUNCTION public.refund_credential_now() RETURNS timestamptz
            LANGUAGE sql VOLATILE SET search_path = pg_catalog AS $$ SELECT '{now:O}'::timestamptz $$;
            """, connection);
        command.ExecuteNonQuery();
    }

    internal static async Task<JsonElement> ReadAttentionAsync(SessionRefreshCookieBrowser admin, string path = Route)
    {
        using var response = await admin.SendAsync(HttpMethod.Get, path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {body}");
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        return JsonElement.Parse(body);
    }

    internal static JsonElement[] Items(JsonElement response, string kind) =>
        [.. response.GetProperty("items").EnumerateArray()
            .Where(row => row.GetProperty("itemKind").GetString() == kind)];

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    internal static void AssertAction(
        JsonElement row,
        string kind,
        Guid? accountId = null,
        Guid? shopId = null,
        Guid? termId = null,
        Guid? exceptionId = null,
        Guid? transferId = null,
        Guid? caseId = null,
        Guid? recoveryId = null,
        string? focus = null)
#pragma warning restore IB1004
    {
        var action = row.GetProperty("action");
        Assert.Equal(kind, action.GetProperty("kind").GetString());
        AssertOptionalGuid(action, "accountId", accountId);
        AssertOptionalGuid(action, "shopId", shopId);
        AssertOptionalGuid(action, "termId", termId);
        AssertOptionalGuid(action, "exceptionId", exceptionId);
        AssertOptionalGuid(action, "transferId", transferId);
        AssertOptionalGuid(action, "caseId", caseId);
        AssertOptionalGuid(action, "recoveryId", recoveryId);
        AssertOptionalString(action, "focus", focus);
    }

    private static void AssertOptionalGuid(JsonElement parent, string property, Guid? expected)
    {
        if (expected is null)
        {
            Assert.Equal(JsonValueKind.Null, parent.GetProperty(property).ValueKind);
            return;
        }

        Assert.Equal(expected.Value, parent.GetProperty(property).GetGuid());
    }

    private static void AssertOptionalString(JsonElement parent, string property, string? expected)
    {
        if (expected is null)
        {
            Assert.Equal(JsonValueKind.Null, parent.GetProperty(property).ValueKind);
            return;
        }

        Assert.Equal(expected, parent.GetProperty(property).GetString());
    }
}
