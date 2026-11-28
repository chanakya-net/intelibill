using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.P0209Fixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class P0707Tests
{
    /// <summary>
    /// A shop that joins after an account-scoped restriction was saved has no restriction publication of its own, so
    /// its pending restriction row must report the delivery metadata of the shop's actual latest snapshot (here a
    /// dead letter) instead of an invented NotQueued/zero-attempt state.
    /// </summary>
    [Fact]
    public async Task StaleAcknowledgementPreservesDisconnectedPermitForShopJoiningAfterRestriction()
    {
        await using var run = await StartPermitRunAsync();
        using var platform = await P0704Tests.SignInPlatformAsync(run.Fixture);
        using var security = await P0704Tests.SignInRoleAsync(
            run.Fixture,
            platform,
            "security-administrator",
            "p0707-joined-security@example.test");
        await run.DeliverAsync();
        var restrictionId = await P0404Tests.SuspendAsync(
            security,
            $"/api/admin/accounts/{run.Account:D}/restrictions",
            "Account",
            null);

        var joined = await CreateTradingShopAsync(run.Fixture.Hosts);
        await P0213Fixture.LinkAsync(run.Account, run.Owner, joined);
        await run.Fixture.DrainAsync(source: true);
        var joinedHead = await LatestEventAsync(run, joined.ShopId);
        await DeadLetterAsync(run, joinedHead);

        var page = await ReadAttentionAsync(security, $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement");
        var row = Assert.Single(
            Items(page, "StaleAcknowledgement"),
            item => item.GetProperty("shopId").GetGuid() == joined.ShopId);
        Assert.Equal("RestrictionPending", row.GetProperty("subKind").GetString());
        Assert.Equal(restrictionId, row.GetProperty("itemId").GetGuid());
        Assert.Equal("NeedsReview", row.GetProperty("status").GetString());
        Assert.Equal("NeedsReview", row.GetProperty("freshness").GetProperty("savedState").GetString());
        AssertDeadLetterDelivery(row, joinedHead);
    }

    /// <summary>
    /// When an older snapshot's Superseded receipt already reports the head's revisions but the head's own delivery is
    /// unresolved (dead-lettered), the ordinary stale-acknowledgement row must stay visible for the head.
    /// </summary>
    [Fact]
    public async Task StaleAcknowledgementPreservesDisconnectedPermitWhenSupersededReceiptCoversHead()
    {
        await using var run = await StartPermitRunAsync();
        using var platform = await P0704Tests.SignInPlatformAsync(run.Fixture);
        using var security = await P0704Tests.SignInRoleAsync(
            run.Fixture,
            platform,
            "security-administrator",
            "p0707-superseded-security@example.test");
        await run.DeliverAsync();
        var path = $"/api/admin/accounts/{run.Account:D}/restrictions";
        await P0404Tests.SuspendAsync(security, path, "Shop", run.Owner.ShopId);
        var older = await LatestEventAsync(run, run.Owner.ShopId);
        await DeferAsync(run, older, "2999-01-01T00:00:00Z");
        var restrictionId = await RestrictionIdAsync(run, older);
        await P0404Tests.SubmitReleaseAsync(security, $"{path}/{restrictionId:D}/release");
        var head = await LatestEventAsync(run, run.Owner.ShopId);

        // The head reaches the merchant first; the older snapshot then arrives and is receipted as Superseded.
        await run.Fixture.DrainAsync(source: true);
        await run.DeliverAsync();
        await DeferAsync(run, older, "2000-01-01T00:00:00Z");
        await run.Fixture.DrainAsync(source: true);
        await run.DeliverAsync();
        Assert.Equal("Superseded", await ReceiptDispositionAsync(run, older));
        await DeadLetterAsync(run, head);

        var page = await ReadAttentionAsync(security, $"{Route}?accountId={run.Account:D}&kind=StaleAcknowledgement");
        var row = Assert.Single(
            Items(page, "StaleAcknowledgement"),
            item => item.GetProperty("subKind").GetString() == "OrdinarySnapshotPending");
        Assert.Equal(head, row.GetProperty("itemId").GetGuid());
        Assert.Equal("NeedsReview", row.GetProperty("status").GetString());
        AssertDeadLetterDelivery(row, head);
    }

    private static void AssertDeadLetterDelivery(JsonElement row, Guid eventId)
    {
        var delivery = row.GetProperty("delivery");
        Assert.Equal(eventId, delivery.GetProperty("eventId").GetGuid());
        Assert.Equal("DeadLetter", delivery.GetProperty("outboxStatus").GetString());
        Assert.Equal("Rejected", delivery.GetProperty("failureCode").GetString());
        Assert.Equal(12, delivery.GetProperty("attempts").GetInt32());
    }

    private static async Task<Guid> LatestEventAsync(P0507Tests.Run run, Guid shop) =>
        (Guid)(await run.Fixture.SourceScalarAsync($"""
            SELECT event_id FROM public.entitlement_snapshots
            WHERE shop_id = '{shop:D}' ORDER BY shop_revision DESC LIMIT 1
            """))!;

    private static async Task<Guid> RestrictionIdAsync(P0507Tests.Run run, Guid eventId) =>
        (Guid)(await run.Fixture.SourceScalarAsync($"""
            SELECT restriction_id FROM public.operational_restriction_deliveries WHERE event_id = '{eventId:D}'
            """))!;

    private static async Task<string?> ReceiptDispositionAsync(P0507Tests.Run run, Guid eventId) =>
        (string?)await run.Fixture.SourceScalarAsync($"""
            SELECT convert_from(payload, 'UTF8')::jsonb->>'disposition' FROM public.entitlement_merchant_inbox
            WHERE event_id = '{eventId:D}' AND kind = 'Acknowledgement'
            """);

    private static Task DeferAsync(P0507Tests.Run run, Guid eventId, string dueAt) =>
        LicensingPostgreSqlFixture.ExecuteAsync(run.Fixture.Hosts.LicensingOwner, $"""
            UPDATE public.entitlement_outbox SET next_attempt_at = '{dueAt}'::timestamptz
            WHERE event_id = '{eventId:D}';
            """);

    private static Task DeadLetterAsync(P0507Tests.Run run, Guid eventId) =>
        LicensingPostgreSqlFixture.ExecuteAsync(run.Fixture.Hosts.LicensingOwner, $"""
            UPDATE public.entitlement_outbox
            SET status = 'DeadLetter', attempts = 12, last_failure = 'Rejected', lease_token = NULL, lease_expires_at = NULL
            WHERE event_id = '{eventId:D}';
            """);
}
