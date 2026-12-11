using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Boundaries where coverage switches source: a trial converted by a later paid start, and a P06 courtesy bridge
/// handing a purchased slot to the incoming shop. Both are evaluated against the facts at the predicted instant.
/// </summary>
public sealed partial class AccessTimelineTests
{
    [Fact]
    public async Task TrialConversionReportsThePaidStartExactly()
    {
        await using var fixture = await SubscriptionRenewalFixture.StartAsync(database, SubscriptionRenewalTests.March31);
        var package = await fixture.PackageAsync(2);
        await FreshPaidStartTests.ApplyTrialAsync(fixture, package.Payer);
        fixture.At(SubscriptionRenewalTests.March31.AddDays(3));
        var quote = await AcceptAsync(package, await FirstQuoteAsync(package, "Year"));
        var attempt = await StartPaymentAsync(package, quote);
        await SimulatorPurchaseFixture.CaptureAsync(package.Payer.Client, quote, attempt);
        fixture.At(SubscriptionRenewalTests.March31.AddDays(4).AddTicks(10));
        await SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, quote, attempt);
        await FreshPaidStartTests.DrainAsync(fixture);
        var paidStarts = SubscriptionRenewalTests.March31.AddDays(4).AddSeconds(1);

        using var platform = await SignInPlatformAsync(fixture.Checkout.Delivery);
        using var support = await SignInRoleAsync(
            fixture.Checkout.Delivery,
            platform,
            "support",
            "access-timeline-convert-support@example.test");
        await AssertSourceSwitchAsync(fixture, support, package.Account, package.Payer.ShopId, paidStarts,
            ("Active", "Trial"), ("Active", "Paid"));
    }

    [Fact]
    public async Task CourtesyCutoverMovesThePaidSlotOntoTheIncomingShop()
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var f = await CoverageExceptionTests.StartPermitFixtureAsync(database, key, CapacityIncreaseQuoteTests.January31);
        var (p, term) = await CoverageExceptionTests.PrepareWithTradingNorthAsync(f);
        var permit = await CoverageExceptionTests.IssueRealPermitAsync(
            f,
            p.Shops[2],
            CoverageExceptionTests.EarlyStart,
            deliverObservation: true);
        var cutover = permit.ValidUntil;
        var id = await CoverageExceptionTests.CreateConsentedExceptionAsync(
            f,
            p,
            term,
            CoverageExceptionTests.EarlyStart,
            cutover,
            "CourtesyBridge",
            cutover);
        var (manager, _) = await f.Checkout.Trial.Catalogue.ManagerAsync("access-timeline.cutover.manager@example.test");
        using var _ = manager;
        var preview = await CoverageExceptionTests.AdminPreviewAsync(manager, p.Account, id);
        using (var approved = await CoverageExceptionTests.AdminApproveAsync(manager, p.Account, id, Guid.NewGuid(), preview,
                   "Approved mid-term branch handover with auditable courtesy bridge"))
        {
            Assert.Equal(HttpStatusCode.Created, approved.StatusCode);
        }

        await CoverageExceptionTests.DrainExceptionProtocolAsync(f);

        var south = p.Shops[3].ShopId;
        await AssertSourceSwitchAsync(f, manager, p.Account, south, cutover, ("Active", "Complimentary"), ("Active", "Paid"));
        // The paid term's retained roster includes the shop its slot was handed to, so a scoped history explains it.
        var history = await ItemsAsync(manager, TimelinePath(p.Account, south));
        var paid = Assert.Single(history, row => Kind(row) == "PaidTermRecorded" && Id(row) == term);
        Assert.Contains(south, paid.GetProperty("shopIds").EnumerateArray().Select(shop => shop.GetGuid()));
        var handoff = Assert.Single(history, row => Kind(row) == "CoverageHandoff");
        Assert.Equal(id, handoff.GetProperty("exceptionId").GetGuid());
    }

    /// <summary>An applied mid-term capacity increase uses its consume event ID, funding times and target revision.</summary>
    [Fact]
    public async Task AppliedCapacityIncreaseKeepsItsOwnRevision()
    {
        await using var fixture = await SubscriptionRenewalFixture.StartAsync(database, CapacityIncreaseQuoteTests.January31);
        var package = await fixture.PackageAsync(3);
        var (purchase, term) = await PurchaseAsync(package, "Month");
        await SeedPaidFactsAsync(fixture.Checkout.Delivery, package.Account, CapacityIncreaseQuoteTests.January31.AddDays(-1), 1);

        using var platform = await fixture.Checkout.Trial.Catalogue.SignInOwnerAsync();
        using var billing = await SignInRoleAsync(
            fixture.Checkout.Delivery,
            platform,
            "billing",
            "access-timeline-capacity-billing@example.test");
        using var support = await SignInRoleAsync(
            fixture.Checkout.Delivery,
            platform,
            "support",
            "access-timeline-capacity-support@example.test");
        var (beforePage, cursor) = await PageAsync(billing, TimelinePath(package.Account, query: "limit=1"));
        Assert.Equal("PaidTermRecorded", Kind(Assert.Single(beforePage)));
        Assert.NotNull(cursor);

        var captureAt = CapacityIncreaseQuoteTests.February14;
        var verifiedAt = captureAt.AddSeconds(15);
        fixture.At(captureAt);
        var order = await PaidCapacityIncreaseTests.IncreaseSeatsAsync(fixture, package, term, purchase.PreviewEndsAt);
        await FreshPaidStartTests.DrainAsync(fixture);
        var attempt = await StartPaymentAsync(package, order);
        await SimulatorPurchaseFixture.CaptureAsync(package.Payer.Client, order, attempt);
        fixture.At(verifiedAt);
        await SimulatorPurchaseFixture.VerifyAsync(package.Payer.Client, order, attempt);
        await FreshPaidStartTests.DrainAsync(fixture);
        await FreshPaidStartTests.DrainAsync(fixture);
        Assert.Equal(1L, await fixture.CountAsync("capacity_increases", $"order_id='{order.OrderId}' AND state='Applied'"));

        // A mid-term capacity increase commits above the earlier fence, so continuing that cursor does not restart.
        var (fencedNext, _) = await PageAsync(billing, TimelinePath(package.Account, query: After(cursor!, 1)));
        Assert.Equal("PaidTermRecorded", Kind(Assert.Single(fencedNext)));
        await AssertCapacityTimelineAsync(fixture, package, billing, support, term, order.OrderId, verifiedAt, captureAt,
            purchase.PreviewEndsAt);
    }

    /// <summary>A manual-receipt capacity increase uses receipt timestamps and never discloses the order ID to Support.</summary>
    [Fact]
    public async Task ManualCapacityIncreaseUsesReceiptTimestampsWithoutLeakingOrderId()
    {
        await using var fixture = await SubscriptionRenewalFixture.StartAsync(
            database,
            CapacityIncreaseQuoteTests.January31,
            ManualPaymentTests.Settings);
        var package = await fixture.PackageAsync(3);
        var (purchase, term) = await PurchaseAsync(package, "Month");
        var receivedAt = CapacityIncreaseQuoteTests.February14;
        var verifiedAt = receivedAt.AddMinutes(5);
        fixture.At(receivedAt);
        var order = await PaidCapacityIncreaseTests.IncreaseSeatsAsync(fixture, package, term, purchase.PreviewEndsAt);
        await FreshPaidStartTests.DrainAsync(fixture);

        fixture.At(verifiedAt);
        using var platform = await SignInPlatformAsync(fixture.Checkout.Delivery);
        using var billing = await SignInRoleAsync(
            fixture.Checkout.Delivery,
            platform,
            "billing",
            "access-timeline-manual-billing@example.test");
        using var support = await SignInRoleAsync(
            fixture.Checkout.Delivery,
            platform,
            "support",
            "access-timeline-manual-support@example.test");
        using (var confirmed = await ComplimentaryGrantFixture.PostAsync(
            billing,
            ManualPaymentTests.Path(order),
            ManualPaymentTests.Receipt(order, receivedAt)))
        {
            Assert.Equal(HttpStatusCode.Created, confirmed.StatusCode);
        }

        await FreshPaidStartTests.DrainAsync(fixture);
        await FreshPaidStartTests.DrainAsync(fixture);
        Assert.Equal(1L, await fixture.CountAsync("capacity_increases",
            $"order_id='{order.OrderId}' AND receipt_id IS NOT NULL AND state='Applied'"));
        await AssertCapacityTimelineAsync(fixture, package, billing, support, term, order.OrderId, verifiedAt, receivedAt,
            purchase.PreviewEndsAt);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task AssertCapacityTimelineAsync(
        SubscriptionRenewalFixture fixture,
        Package package,
        SessionRefreshCookieBrowser billing,
        SessionRefreshCookieBrowser support, Guid term, Guid orderId, DateTimeOffset verifiedAt, DateTimeOffset effectiveAt,
        DateTimeOffset endsAt)
#pragma warning restore IB1004
    {
        var target = (long)(await fixture.ScalarAsync($"SELECT target_revision FROM capacity_increases WHERE order_id='{orderId}'"))!;
        var consumeEvent = (Guid)(await fixture.ScalarAsync($"SELECT consume_event FROM capacity_increases WHERE order_id='{orderId}'"))!;
        Assert.NotEqual(orderId, consumeEvent);
        var access = await ShopAccessAsync(support, package.Account, package.Payer.ShopId);
        var revision = Assert.Single(access.Body.GetProperty("revision").GetProperty("decisions").EnumerateArray(),
            change => change.GetProperty("source").GetString() == "capacity-target");
        Assert.Equal((consumeEvent, target), (revision.GetProperty("id").GetGuid(), revision.GetProperty("revision").GetInt64()));

        var billingItems = await ItemsAsync(billing, TimelinePath(package.Account));
        var full = Assert.Single(billingItems, row => Kind(row) == "CapacityIncreased");
        AssertTimelineItemFields(full, commercial: true);
        var paid = Assert.Single(billingItems, row => Kind(row) == "PaidTermRecorded" && Id(row) == term);
        Assert.True(Array.IndexOf(billingItems, full) < Array.IndexOf(billingItems, paid));
        Assert.Equal((consumeEvent, "capacity-target", target, term), (Id(full), full.GetProperty("revisionSource").GetString(),
            full.GetProperty("revision").GetInt64(), full.GetProperty("termId").GetGuid()));
        Assert.Equal(package.Shops.Select(shop => shop.ShopId).Order(),
            full.GetProperty("shopIds").EnumerateArray().Select(shop => shop.GetGuid()).Order());
        Assert.Equal((verifiedAt, effectiveAt, endsAt), (full.GetProperty("recordedAt").GetDateTimeOffset(),
            full.GetProperty("effectiveAt").GetDateTimeOffset(), full.GetProperty("endsAt").GetDateTimeOffset()));
        Assert.True(verifiedAt > paid.GetProperty("recordedAt").GetDateTimeOffset());
        Assert.Equal(orderId, full.GetProperty("commercial").GetProperty("orderId").GetGuid());

        var supportItems = await ItemsAsync(support, TimelinePath(package.Account, package.Shops[1].ShopId));
        var plain = Assert.Single(supportItems, row => Kind(row) == "CapacityIncreased");
        AssertTimelineItemFields(plain, commercial: false);
        var supportPaid = Assert.Single(supportItems, row => Kind(row) == "PaidTermRecorded" && Id(row) == term);
        Assert.True(Array.IndexOf(supportItems, plain) < Array.IndexOf(supportItems, supportPaid));
        Assert.Equal(consumeEvent, Id(plain));
        Assert.Equal((verifiedAt, effectiveAt, endsAt), (plain.GetProperty("recordedAt").GetDateTimeOffset(),
            plain.GetProperty("effectiveAt").GetDateTimeOffset(), plain.GetProperty("endsAt").GetDateTimeOffset()));
        Assert.False(plain.TryGetProperty("commercial", out _));
        Assert.DoesNotContain(orderId.ToString("D"), plain.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(orderId.ToString("D"), JsonSerializer.Serialize(supportItems), StringComparison.OrdinalIgnoreCase);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    /// <summary>One microsecond before the switch the prediction names it; at and after it the new source is read.</summary>
    private static async Task AssertSourceSwitchAsync(
        SubscriptionRenewalFixture fixture,
        SessionRefreshCookieBrowser admin,
        Guid account,
        Guid shop,
        DateTimeOffset boundary, (string State, string Basis) before, (string State, string Basis) after)
#pragma warning restore IB1004
    {
        fixture.At(boundary - Microsecond);
        var early = await ShopAccessAsync(admin, account, shop);
        Assert.Equal(before, (early.State, early.Basis));
        Assert.Equal(boundary, early.Next.GetProperty("at").GetDateTimeOffset());
        Assert.Equal($"[\"{after.Basis}CoverageStarts\"]", early.Next.GetProperty("causes").GetRawText());
        Assert.Equal(after, (early.Next.GetProperty("stateAfter").GetString(), early.Next.GetProperty("basisAfter").GetString()));
        foreach (var instant in new[] { boundary, boundary + Microsecond })
        {
            fixture.At(instant);
            var later = await ShopAccessAsync(admin, account, shop);
            Assert.Equal(after, (later.State, later.Basis));
            Assert.Equal(instant, later.EvaluatedAt);
        }
    }

    private static async Task<AccessRead> ShopAccessAsync(SessionRefreshCookieBrowser admin, Guid account, Guid shop)
    {
        var overview = await ReadAsync(await admin.SendAsync(HttpMethod.Get, OverviewPath(account, shop)));
        var access = Assert.Single(overview.GetProperty("items").EnumerateArray()).GetProperty("access");
        Assert.Equal(JsonValueKind.Object, access.ValueKind);
        return new(access.GetProperty("state").GetString(), access.GetProperty("basis").GetString(), access.GetProperty("nextChange"),
            access, overview.GetProperty("evaluatedAt").GetDateTimeOffset());
    }
}
