using System.Net;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.P0308Fixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Boundaries where coverage switches source: a trial converted by a later paid start, and a P06 courtesy bridge
/// handing a purchased slot to the incoming shop. Both are evaluated against the facts at the predicted instant.
/// </summary>
public sealed partial class P0704Tests
{
    [Fact]
    public async Task TrialConversionReportsThePaidStartExactly()
    {
        await using var fixture = await P0308Fixture.StartAsync(database, P0308Tests.March31);
        var package = await fixture.PackageAsync(2);
        await P0309Tests.ApplyTrialAsync(fixture, package.Payer);
        fixture.At(P0308Tests.March31.AddDays(3));
        var quote = await AcceptAsync(package, await FirstQuoteAsync(package, "Year"));
        var attempt = await StartPaymentAsync(package, quote);
        await P0302Fixture.CaptureAsync(package.Payer.Client, quote, attempt);
        fixture.At(P0308Tests.March31.AddDays(4).AddTicks(10));
        await P0302Fixture.VerifyAsync(package.Payer.Client, quote, attempt);
        await P0309Tests.DrainAsync(fixture);
        var paidStarts = P0308Tests.March31.AddDays(4).AddSeconds(1);

        using var platform = await SignInPlatformAsync(fixture.Checkout.Delivery);
        using var support = await SignInRoleAsync(fixture.Checkout.Delivery, platform, "support", "p0704-convert-support@example.test");
        await AssertSourceSwitchAsync(fixture, support, package.Account, package.Payer.ShopId, paidStarts,
            ("Active", "Trial"), ("Active", "Paid"));
    }

    [Fact]
    public async Task CourtesyCutoverMovesThePaidSlotOntoTheIncomingShop()
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        await using var f = await P0606Tests.StartPermitFixtureAsync(database, key, P0601Tests.January31);
        var (p, term) = await P0606Tests.PrepareWithTradingNorthAsync(f);
        var permit = await P0606Tests.IssueRealPermitAsync(f, p.Shops[2], P0606Tests.EarlyStart, deliverObservation: true);
        var cutover = permit.ValidUntil;
        var id = await P0606Tests.CreateConsentedExceptionAsync(f, p, term, P0606Tests.EarlyStart, cutover, "CourtesyBridge", cutover);
        var (manager, _) = await f.Checkout.Trial.Catalogue.ManagerAsync("p0704.cutover.manager@example.test");
        using var _ = manager;
        var preview = await P0606Tests.AdminPreviewAsync(manager, p.Account, id);
        using (var approved = await P0606Tests.AdminApproveAsync(manager, p.Account, id, Guid.NewGuid(), preview,
                   "Approved mid-term branch handover with auditable courtesy bridge"))
            Assert.Equal(HttpStatusCode.Created, approved.StatusCode);
        await P0606Tests.DrainExceptionProtocolAsync(f);

        var south = p.Shops[3].ShopId;
        await AssertSourceSwitchAsync(f, manager, p.Account, south, cutover, ("Active", "Complimentary"), ("Active", "Paid"));
        // The paid term's retained roster includes the shop its slot was handed to, so a scoped history explains it.
        var history = await ItemsAsync(manager, TimelinePath(p.Account, south));
        var paid = Assert.Single(history, row => Kind(row) == "PaidTermRecorded" && Id(row) == term);
        Assert.Contains(south, paid.GetProperty("shopIds").EnumerateArray().Select(shop => shop.GetGuid()));
        Assert.Single(history, row => Kind(row) == "CoverageHandoff");
    }

    /// <summary>An applied capacity increase is its own decision with its own target revision and the term's roster.</summary>
    [Fact]
    public async Task AppliedCapacityIncreaseKeepsItsOwnRevision()
    {
        await using var fixture = await P0308Fixture.StartAsync(database, P0202Fixture.WholeSecondNow());
        var package = await fixture.PackageAsync(3);
        // As in P06-02: the published plan is effective once the shared clocks pass its publication.
        var now = P0202Fixture.WholeSecondNow().AddSeconds(1);
        fixture.At(now);
        fixture.Hosts.Fixture.Clock.Now = now;
        var (purchase, term) = await PurchaseAsync(package, "Month");
        var order = await P0602Tests.IncreaseSeatsAsync(fixture, package, term, purchase.PreviewEndsAt);
        await P0309Tests.DrainAsync(fixture);
        await PayAsync(package, order);
        await P0309Tests.DrainAsync(fixture);
        await P0309Tests.DrainAsync(fixture);
        Assert.Equal(1L, await fixture.CountAsync("capacity_increases", $"order_id='{order.OrderId}' AND state='Applied'"));

        using var platform = await SignInPlatformAsync(fixture.Checkout.Delivery);
        using var billing = await SignInRoleAsync(fixture.Checkout.Delivery, platform, "billing", "p0704-capacity-billing@example.test");
        using var support = await SignInRoleAsync(fixture.Checkout.Delivery, platform, "support", "p0704-capacity-support@example.test");
        var full = Assert.Single(await ItemsAsync(billing, TimelinePath(package.Account)), row => Kind(row) == "CapacityIncreased");
        var target = (long)(await fixture.ScalarAsync($"SELECT target_revision FROM capacity_increases WHERE order_id='{order.OrderId}'"))!;
        Assert.Equal((order.OrderId, "capacity-target", target, term), (Id(full), full.GetProperty("revisionSource").GetString(),
            full.GetProperty("revision").GetInt64(), full.GetProperty("termId").GetGuid()));
        Assert.Equal(package.Shops.Select(shop => shop.ShopId).Order(),
            full.GetProperty("shopIds").EnumerateArray().Select(shop => shop.GetGuid()).Order());
        Assert.Equal(JsonValueKind.String, full.GetProperty("recordedAt").ValueKind);
        Assert.Equal(order.OrderId, full.GetProperty("commercial").GetProperty("orderId").GetGuid());
        var plain = Assert.Single(await ItemsAsync(support, TimelinePath(package.Account, package.Shops[1].ShopId)),
            row => Kind(row) == "CapacityIncreased");
        Assert.False(plain.TryGetProperty("commercial", out _));
    }

    /// <summary>One microsecond before the switch the prediction names it; at and after it the new source is read.</summary>
    private static async Task AssertSourceSwitchAsync(P0308Fixture fixture, P0110CookieBrowser admin, Guid account, Guid shop,
        DateTimeOffset boundary, (string State, string Basis) before, (string State, string Basis) after)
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

    private static async Task<AccessRead> ShopAccessAsync(P0110CookieBrowser admin, Guid account, Guid shop)
    {
        var overview = await ReadAsync(await admin.SendAsync(HttpMethod.Get, OverviewPath(account, shop)));
        var access = Assert.Single(overview.GetProperty("items").EnumerateArray()).GetProperty("access");
        Assert.Equal(JsonValueKind.Object, access.ValueKind);
        return new(access.GetProperty("state").GetString(), access.GetProperty("basis").GetString(), access.GetProperty("nextChange"),
            access, overview.GetProperty("evaluatedAt").GetDateTimeOffset());
    }
}
