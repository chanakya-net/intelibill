using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class AccessTimelineTests
{
    private static readonly TimeSpan Microsecond = TimeSpan.FromTicks(10);

    [Fact]
    public async Task ShopOverviewExplainsBasisAtExactBoundaries()
    {
        var clock = new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() };
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, businessClock: clock);
        var start = clock.Now;
        var courtesy = await CourtesyShopAsync(fixture);
        var trial = await TrialShopAsync(fixture);
        var (paidOwner, paid) = await OpenPaidShopAsync(fixture);
        using var platform = await SignInPlatformAsync(fixture);
        using var support = await SignInRoleAsync(fixture, platform, "support", "access-timeline-basis-support@example.test");
        using var security = await SignInRoleAsync(
            fixture,
            platform,
            "security-administrator",
            "access-timeline-basis-security@example.test");

        var paidEnds = MonthAnchor(start).AddMonths(1).ToUniversalTime();
        await AssertBoundaryAsync(support, clock, paid, paidEnds, ("Active", "Paid"), ("Grace", "Paid"), "PaidThroughEnds");
        await AssertBoundaryAsync(support, clock, paid, paidEnds.AddDays(7), ("Grace", "Paid"), ("Expired", "Paid"), "GraceEnds");
        await AssertBoundaryAsync(support, clock, trial, start.AddDays(14), ("Active", "Trial"), ("Expired", "Trial"), "TrialEnds");
        await AssertExpiredHiddenFromSecurityAsync(support, security, trial);
        await AssertCourtesyEndsAsync(support, clock, courtesy, start.AddDays(5));

        clock.Now = start;
        await AssertRestrictionStaysBesideAgreementAsync(support, security, paid, paidOwner.ShopId, paidEnds);
        await ReviewedShopReopeningTests.CloseShopAsync(paidOwner, paid);
        var closed = Assert.Single((await ReadAsync(await support.SendAsync(HttpMethod.Get, OverviewPath(paid))))
            .GetProperty("items").EnumerateArray());
        Assert.Equal("Closed", closed.GetProperty("closure").GetProperty("state").GetString());
        Assert.Equal(["Restriction", "Closure"], closed.GetProperty("blockedBy").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal("Active", closed.GetProperty("access").GetProperty("state").GetString());
        // Security learns that a restriction blocks trading, never that the shop is also closed.
        var hidden = Assert.Single((await ReadAsync(await security.SendAsync(HttpMethod.Get, OverviewPath(paid))))
            .GetProperty("items").EnumerateArray());
        Assert.Equal(("Blocked", "[\"Restriction\"]"),
            (hidden.GetProperty("trading").GetString(), hidden.GetProperty("blockedBy").GetRawText()));
        Assert.False(hidden.TryGetProperty("closure", out _));
        Assert.DoesNotContain("closedAt", (await ReadAsync(await security.SendAsync(HttpMethod.Get, OverviewPath(paid))))
            .GetProperty("account").GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShopOverviewExplainsBasisAtExactBoundariesBeyondTwelveCourtesyWindows()
    {
        await using var f = await SubscriptionRenewalFixture.StartAsync(database, CapacityIncreaseQuoteTests.January31);
        var package = await f.PackageAsync(2);
        var (purchase, _) = await SubscriptionRenewalFixture.PurchaseAsync(package, "Month");
        var manager = f.Checkout.Trial.CatalogueManager!;
        for (var index = 1; index <= 12; index++)
        {
            var starts = CapacityIncreaseQuoteTests.January31.AddDays(index);
            await ComplimentaryGrantFixture.GrantAsync(
                manager,
                package.Account,
                ComplimentaryGrantFixture.Draft([package.Payer.ShopId], starts, starts.AddHours(6)));
        }
        var access = await ShopAccessAsync(manager, package.Account, package.Payer.ShopId);
        Assert.Equal("Paid", access.Basis);
        Assert.Equal(purchase.PreviewEndsAt, access.Next.GetProperty("at").GetDateTimeOffset());
        Assert.Equal("Grace", access.Next.GetProperty("stateAfter").GetString());
    }

    /// <summary>An expired agreement blocks trading for readers of Access; Security sees neither the cause nor Allowed.</summary>
    private static async Task AssertExpiredHiddenFromSecurityAsync(
        SessionRefreshCookieBrowser support,
        SessionRefreshCookieBrowser security,
        Guid account)
    {
        var visible = Assert.Single((await ReadAsync(await support.SendAsync(HttpMethod.Get, OverviewPath(account))))
            .GetProperty("items").EnumerateArray());
        Assert.Equal(("Blocked", "[\"Agreement\"]"),
            (visible.GetProperty("trading").GetString(), visible.GetProperty("blockedBy").GetRawText()));
        var hidden = Assert.Single((await ReadAsync(await security.SendAsync(HttpMethod.Get, OverviewPath(account))))
            .GetProperty("items").EnumerateArray());
        Assert.Equal(("Unknown", 0), (hidden.GetProperty("trading").GetString(), hidden.GetProperty("blockedBy").GetArrayLength()));
        Assert.False(hidden.TryGetProperty("access", out _));
        Assert.False(hidden.TryGetProperty("closure", out _));
    }

    /// <summary>The courtesy grant names its end exactly; at and after it the shop reads what the prediction said.</summary>
    private static async Task AssertCourtesyEndsAsync(
        SessionRefreshCookieBrowser support,
        BillingDelegationClock clock,
        Guid courtesy,
        DateTimeOffset ends)
    {
        clock.Now = ends - Microsecond;
        var granted = await AccessAsync(support, courtesy);
        Assert.Equal(("Active", "Complimentary"), (granted.State, granted.Basis));
        Assert.Equal(ends, granted.Next.GetProperty("at").GetDateTimeOffset());
        var predicted = (granted.Next.GetProperty("stateAfter").GetString(), granted.Next.GetProperty("basisAfter").GetString());
        Assert.NotEqual(("Active", "Complimentary"), predicted);
        foreach (var instant in new[] { ends, ends + Microsecond })
        {
            clock.Now = instant;
            var later = await AccessAsync(support, courtesy);
            Assert.Equal(predicted, (later.State, later.Basis));
            Assert.Equal(instant, later.EvaluatedAt);
        }
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    /// <summary>One microsecond before, at and after the boundary, against the exact instant the server reports.</summary>
    private static async Task AssertBoundaryAsync(
        SessionRefreshCookieBrowser admin,
        BillingDelegationClock clock,
        Guid account,
        DateTimeOffset boundary,
        (string State, string Basis) before, (string State, string Basis) after, string cause)
#pragma warning restore IB1004
    {
        clock.Now = boundary - Microsecond;
        var early = await AccessAsync(admin, account);
        Assert.Equal(before, (early.State, early.Basis));
        Assert.Equal(boundary, early.Next.GetProperty("at").GetDateTimeOffset());
        Assert.Equal([cause], early.Next.GetProperty("causes").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal(after.State, early.Next.GetProperty("stateAfter").GetString());
        Assert.Equal("Computed", early.Body.GetProperty("graceBoundary").GetString());
        foreach (var instant in new[] { boundary, boundary + Microsecond })
        {
            clock.Now = instant;
            var later = await AccessAsync(admin, account);
            Assert.Equal(after, (later.State, later.Basis));
            Assert.Equal(instant, later.EvaluatedAt);
            if (later.Next.ValueKind == JsonValueKind.Object)
            {
                Assert.True(later.Next.GetProperty("at").GetDateTimeOffset() > instant);
            }
        }
    }

    /// <summary>An account suspension blocks trading without changing or extending the agreement it overlays.</summary>
    private static async Task AssertRestrictionStaysBesideAgreementAsync(
        SessionRefreshCookieBrowser support,
        SessionRefreshCookieBrowser security,
        Guid account, Guid shop, DateTimeOffset paidEnds)
    {
        var previous = (await AccessAsync(support, account)).Body.GetProperty("revision");
        var restriction = await RestrictionReleaseTests.SuspendAsync(
            security,
            $"/api/admin/accounts/{account:D}/restrictions",
            "Account",
            null);
        var overview = await ReadAsync(await support.SendAsync(HttpMethod.Get, OverviewPath(account)));
        var item = Assert.Single(overview.GetProperty("items").EnumerateArray());
        Assert.Equal(shop, item.GetProperty("shopId").GetGuid());
        Assert.Equal("Blocked", item.GetProperty("trading").GetString());
        Assert.Equal(["Restriction"], item.GetProperty("blockedBy").EnumerateArray().Select(entry => entry.GetString()));
        var access = item.GetProperty("access");
        Assert.Equal(("Active", "Paid"), (access.GetProperty("state").GetString(), access.GetProperty("basis").GetString()));
        Assert.Equal(previous.GetRawText(), access.GetProperty("revision").GetRawText());
        Assert.Equal(paidEnds, access.GetProperty("paidThrough").GetDateTimeOffset());
        var saved = Assert.Single(overview.GetProperty("account").GetProperty("restrictions").EnumerateArray());
        Assert.Equal((restriction, "Account", "Security", true), (saved.GetProperty("id").GetGuid(), saved.GetProperty("scope").GetString(),
            saved.GetProperty("mode").GetString(), saved.GetProperty("inForce").GetBoolean()));
        var redacted = await ReadAsync(await security.SendAsync(HttpMethod.Get, OverviewPath(account)));
        var securityItem = Assert.Single(redacted.GetProperty("items").EnumerateArray());
        Assert.False(securityItem.TryGetProperty("access", out _));
        Assert.Equal(["Restriction"], securityItem.GetProperty("blockedBy").EnumerateArray().Select(entry => entry.GetString()));
    }

    /// <summary>
    /// A suspension saved to start later never becomes the agreement's next change. Readers without the Restrictions
    /// section see neither its time nor a misleading state after it; once in force they see only that it blocks trading.
    /// </summary>
    [Fact]
    public async Task FutureRestrictionStaysOutOfTheAgreementsNextChange()
    {
        var clock = new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() };
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, businessClock: clock);
        var (_, account) = await OpenPaidShopAsync(fixture);
        using var platform = await SignInPlatformAsync(fixture);
        using var security = await SignInRoleAsync(
            fixture,
            platform,
            "security-administrator",
            "access-timeline-future-security@example.test");
        using var support = await SignInRoleAsync(fixture, platform, "support", "access-timeline-future-support@example.test");
        var paidEnds = MonthAnchor(clock.Now).AddMonths(1).ToUniversalTime();
        var effective = clock.Now.AddSeconds(Math.Floor((paidEnds - clock.Now).TotalSeconds / 2));
        var restriction = await SuspendFromAsync(security, account, effective);
        var saved = Assert.Single((await ReadAsync(await support.SendAsync(HttpMethod.Get, OverviewPath(account))))
            .GetProperty("account").GetProperty("restrictions").EnumerateArray());
        Assert.Equal((restriction, effective, false),
            (saved.GetProperty("id").GetGuid(), saved.GetProperty("effectiveAt").GetDateTimeOffset(),
                saved.GetProperty("inForce").GetBoolean()));

        using var billing = await SignInRoleAsync(fixture, platform, "billing", "access-timeline-future-billing@example.test");
        using var manager = await SignInRoleAsync(fixture, platform, "licensing-manager", "access-timeline-future-manager@example.test");
        foreach (var (reader, hidden) in new[] { (billing, true), (manager, true), (support, false) })
        {
            clock.Now = effective - Microsecond;
            await AssertAgreementUnchangedAsync(reader, account, paidEnds, effective, ("Allowed", "[]"), hidden);
            clock.Now = effective;
            await AssertAgreementUnchangedAsync(reader, account, paidEnds, effective, ("Blocked", "[\"Restriction\"]"), hidden);
        }
    }

    private static async Task AssertAgreementUnchangedAsync(SessionRefreshCookieBrowser reader, Guid account, DateTimeOffset paidEnds,
        DateTimeOffset restrictionStart, (string Trading, string BlockedBy) expected, bool hidden)
    {
        var overview = await ReadAsync(await reader.SendAsync(HttpMethod.Get, OverviewPath(account)));
        var item = Assert.Single(overview.GetProperty("items").EnumerateArray());
        Assert.Equal(expected, (item.GetProperty("trading").GetString(), item.GetProperty("blockedBy").GetRawText()));
        var next = item.GetProperty("access").GetProperty("nextChange");
        Assert.Equal(("Active", "Paid"), (item.GetProperty("access").GetProperty("state").GetString(),
            item.GetProperty("access").GetProperty("basis").GetString()));
        Assert.Equal((paidEnds, "[\"PaidThroughEnds\"]", "Grace"), (next.GetProperty("at").GetDateTimeOffset(),
            next.GetProperty("causes").GetRawText(), next.GetProperty("stateAfter").GetString()));
        // The evaluation instant may coincide with the restriction start; only the reported facts must not name it.
        if (hidden)
        {
            Assert.DoesNotContain(JsonSerializer.Serialize(restrictionStart).Trim('"'), item.GetRawText(), StringComparison.Ordinal);
        }

        if (hidden)
        {
            Assert.False(overview.GetProperty("account").TryGetProperty("restrictions", out _));
        }
    }

    private static async Task<Guid> SuspendFromAsync(SessionRefreshCookieBrowser security, Guid account, DateTimeOffset effectiveAt)
    {
        var path = $"/api/admin/accounts/{account:D}/restrictions";
        using var preview = await ComplimentaryGrantFixture.PostAsync(
            security,
            path + "/preview",
            new { scope = "Account", shopId = (Guid?)null });
        var impact = await preview.Content.ReadFromJsonAsync<JsonElement>();
        using var saved = await ComplimentaryGrantFixture.PostAsync(security, path, new
        {
            scope = "Account",
            shopId = (Guid?)null,
            mode = "Trading",
            effectiveAt,
            expectedVersion = impact.GetProperty("version").GetInt64(),
            impactDigest = impact.GetProperty("impactDigest").GetString(),
            operationKey = Guid.NewGuid(),
            customerExplanation = "Trading pauses for a scheduled review.",
            internalReason = "Scheduled review.",
            reviewReference = "CASE-927",
        });
        Assert.True(saved.StatusCode == System.Net.HttpStatusCode.Created, await saved.Content.ReadAsStringAsync());
        return (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private sealed record AccessRead(string? State, string? Basis, JsonElement Next, JsonElement Body, DateTimeOffset EvaluatedAt);

    private static async Task<AccessRead> AccessAsync(SessionRefreshCookieBrowser admin, Guid account)
    {
        var overview = await ReadAsync(await admin.SendAsync(HttpMethod.Get, OverviewPath(account)));
        var access = Assert.Single(overview.GetProperty("items").EnumerateArray()).GetProperty("access");
        return new(access.GetProperty("state").GetString(), access.GetProperty("basis").GetString(), access.GetProperty("nextChange"),
            access, overview.GetProperty("evaluatedAt").GetDateTimeOffset());
    }

    private static async Task<Guid> TrialShopAsync(EntitlementDeliveryFixture fixture)
    {
        var owner = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await CreateAccountAsync(owner.Client);
        // The seeded affiliation predates the consent, as the ShopAffiliation flow would have applied it.
        await AffiliateAsync(fixture.Hosts, account, owner.UserId, owner.ShopId, owner.UserId, null,
            fixture.Hosts.StatusClock.Now.AddDays(-1), null);
        var trial = await ShopTrialTests.StartAndWaitAsync(owner, fixture.Trial.Accept());
        Assert.True(trial.Status == "Applied", trial.Reason);
        return account;
    }

    private static async Task<Guid> CourtesyShopAsync(EntitlementDeliveryFixture fixture)
    {
        var (owner, account) = await SynchronizationStatusTests.LinkAndConfirmAsync(fixture);
        await SynchronizationStatusTests.SaveGrantAsync(fixture, fixture.Trial.CatalogueManager!, account, owner.ShopId);
        return account;
    }
}
