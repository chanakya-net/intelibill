using System.Text.Json;
using Intelibill.Domain.Enums;
using static Intelibill.Licensing.Integration.Tests.P0209Fixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class P0704Tests
{
    private static readonly TimeSpan Microsecond = TimeSpan.FromTicks(10);

    [Fact]
    public async Task ShopOverviewExplainsBasisAtExactBoundaries()
    {
        var clock = new P0201Clock { Now = P0202Fixture.WholeSecondNow() };
        await using var fixture = await P0213Fixture.StartAsync(database, businessClock: clock);
        var start = clock.Now;
        var courtesy = await CourtesyShopAsync(fixture);
        var trial = await TrialShopAsync(fixture);
        var (paidOwner, paid) = await OpenPaidShopAsync(fixture);
        using var platform = await SignInPlatformAsync(fixture);
        using var support = await SignInRoleAsync(fixture, platform, "support", "p0704-basis-support@example.test");
        using var security = await SignInRoleAsync(fixture, platform, "security-administrator", "p0704-basis-security@example.test");

        var paidEnds = MonthAnchor(start).AddMonths(1).ToUniversalTime();
        await AssertBoundaryAsync(support, clock, paid, paidEnds, ("Active", "Paid"), ("Grace", "Paid"), "PaidThroughEnds");
        await AssertBoundaryAsync(support, clock, paid, paidEnds.AddDays(7), ("Grace", "Paid"), ("Expired", "Paid"), "GraceEnds");
        await AssertBoundaryAsync(support, clock, trial, start.AddDays(14), ("Active", "Trial"), ("Expired", "Trial"), "TrialEnds");
        var courtesyEnds = start.AddDays(5);
        clock.Now = courtesyEnds - Microsecond;
        var granted = await AccessAsync(support, courtesy);
        Assert.Equal(("Active", "Complimentary"), (granted.State, granted.Basis));
        Assert.Equal(courtesyEnds, granted.Next.GetProperty("at").GetDateTimeOffset());
        Assert.Contains("GrantEnds", granted.Next.GetProperty("causes").EnumerateArray().Select(cause => cause.GetString()));
        Assert.NotEqual("Active", granted.Next.GetProperty("stateAfter").GetString());

        clock.Now = start;
        await AssertRestrictionStaysBesideAgreementAsync(support, security, paid, paidOwner.ShopId, paidEnds);
        await P0417Tests.CloseShopAsync(paidOwner, paid);
        var closed = Assert.Single((await ReadAsync(await support.SendAsync(HttpMethod.Get, OverviewPath(paid))))
            .GetProperty("items").EnumerateArray());
        Assert.Equal("Closed", closed.GetProperty("closure").GetProperty("state").GetString());
        Assert.Equal(["Restriction", "Closure"], closed.GetProperty("blockedBy").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal("Active", closed.GetProperty("access").GetProperty("state").GetString());
    }

    /// <summary>One microsecond before, at and after the boundary, against the exact instant the server reports.</summary>
    private static async Task AssertBoundaryAsync(P0110CookieBrowser admin, P0201Clock clock, Guid account, DateTimeOffset boundary,
        (string State, string Basis) before, (string State, string Basis) after, string cause)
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
                Assert.True(later.Next.GetProperty("at").GetDateTimeOffset() > instant);
        }
    }

    /// <summary>An account suspension blocks trading without changing or extending the agreement it overlays.</summary>
    private static async Task AssertRestrictionStaysBesideAgreementAsync(P0110CookieBrowser support, P0110CookieBrowser security,
        Guid account, Guid shop, DateTimeOffset paidEnds)
    {
        var restriction = await P0404Tests.SuspendAsync(security, $"/api/admin/accounts/{account:D}/restrictions", "Account", null);
        var overview = await ReadAsync(await support.SendAsync(HttpMethod.Get, OverviewPath(account)));
        var item = Assert.Single(overview.GetProperty("items").EnumerateArray());
        Assert.Equal(shop, item.GetProperty("shopId").GetGuid());
        Assert.Equal("Blocked", item.GetProperty("trading").GetString());
        Assert.Equal(["Restriction"], item.GetProperty("blockedBy").EnumerateArray().Select(entry => entry.GetString()));
        var access = item.GetProperty("access");
        Assert.Equal(("Active", "Paid"), (access.GetProperty("state").GetString(), access.GetProperty("basis").GetString()));
        Assert.Equal(paidEnds, access.GetProperty("paidThrough").GetDateTimeOffset());
        var saved = Assert.Single(overview.GetProperty("account").GetProperty("restrictions").EnumerateArray());
        Assert.Equal((restriction, "Account", "Security", true), (saved.GetProperty("id").GetGuid(), saved.GetProperty("scope").GetString(),
            saved.GetProperty("mode").GetString(), saved.GetProperty("inForce").GetBoolean()));
        var redacted = await ReadAsync(await security.SendAsync(HttpMethod.Get, OverviewPath(account)));
        var securityItem = Assert.Single(redacted.GetProperty("items").EnumerateArray());
        Assert.False(securityItem.TryGetProperty("access", out _));
        Assert.Equal(["Restriction"], securityItem.GetProperty("blockedBy").EnumerateArray().Select(entry => entry.GetString()));
    }

    private sealed record AccessRead(string? State, string? Basis, JsonElement Next, JsonElement Body, DateTimeOffset EvaluatedAt);

    private static async Task<AccessRead> AccessAsync(P0110CookieBrowser admin, Guid account)
    {
        var overview = await ReadAsync(await admin.SendAsync(HttpMethod.Get, OverviewPath(account)));
        var access = Assert.Single(overview.GetProperty("items").EnumerateArray()).GetProperty("access");
        return new(access.GetProperty("state").GetString(), access.GetProperty("basis").GetString(), access.GetProperty("nextChange"),
            access, overview.GetProperty("evaluatedAt").GetDateTimeOffset());
    }

    private static async Task<Guid> TrialShopAsync(P0213Fixture fixture)
    {
        var owner = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await CreateAccountAsync(owner.Client);
        // The seeded affiliation predates the consent, as the P02-05 flow would have applied it.
        await AffiliateAsync(fixture.Hosts, account, owner.UserId, owner.ShopId, owner.UserId, null,
            fixture.Hosts.StatusClock.Now.AddDays(-1), null);
        var trial = await P0210Tests.StartAndWaitAsync(owner, fixture.Trial.Accept());
        Assert.True(trial.Status == "Applied", trial.Reason);
        return account;
    }

    private static async Task<Guid> CourtesyShopAsync(P0213Fixture fixture)
    {
        var (owner, account) = await P0214Tests.LinkAndConfirmAsync(fixture);
        await P0214Tests.SaveGrantAsync(fixture, fixture.Trial.CatalogueManager!, account, owner.ShopId);
        return account;
    }
}
