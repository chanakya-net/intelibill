using System.Globalization;
using System.Net;
using System.Text.Json;
using Intelibill.Licensing.Domain.Policies;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class AccessTimelineTests
{
    private const int TiedTerms = 105;

    [Fact]
    public async Task TimelinePagesImmutableDecisionsAcrossScopes()
    {
        var clock = new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() };
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, businessClock: clock);
        var (first, account) = await OpenPaidShopAsync(fixture);
        var (second, _) = await OpenPaidShopAsync(fixture, first, account);
        using var platform = await SignInPlatformAsync(fixture);
        using var support = await SignInRoleAsync(fixture, platform, "support", "access-timeline-history-support@example.test");
        using var billing = await SignInRoleAsync(fixture, platform, "billing", "access-timeline-history-billing@example.test");
        using var security = await SignInRoleAsync(
            fixture,
            platform,
            "security-administrator",
            "access-timeline-history-security@example.test");
        var restrictions = $"/api/admin/accounts/{account:D}/restrictions";
        var accountWide = await RestrictionReleaseTests.SuspendAsync(security, restrictions, "Account", null);
        var shopOnly = await RestrictionReleaseTests.SuspendAsync(security, restrictions, "Shop", second.ShopId, "Trading");
        await RestrictionReleaseTests.SubmitReleaseAsync(security, $"{restrictions}/{shopOnly:D}/release");
        await ReviewedShopReopeningTests.CloseShopAsync(first, account);

        var history = await ItemsAsync(support, TimelinePath(account));
        Assert.Equal(history.OrderByDescending(row => row.GetProperty("recordedAt").GetDateTimeOffset()).Select(Id), history.Select(Id));
        var account1 = Single(history, "SuspensionRecorded", accountWide);
        Assert.Equal(("Account", 0), (account1.GetProperty("scope").GetString(), account1.GetProperty("shopIds").GetArrayLength()));
        var released = Assert.Single(history, row => Kind(row) == "SuspensionReleased");
        Assert.Equal((shopOnly, "Trading", 2L), (released.GetProperty("relatedId").GetGuid(), released.GetProperty("mode").GetString(),
            released.GetProperty("revision").GetInt64()));
        Assert.Equal([second.ShopId], released.GetProperty("shopIds").EnumerateArray().Select(shop => shop.GetGuid()));
        var closed = Assert.Single(history, row => Kind(row) == "ShopClosed");
        Assert.Equal([first.ShopId], closed.GetProperty("shopIds").EnumerateArray().Select(shop => shop.GetGuid()));
        Assert.Equal(2, history.Count(row => Kind(row) == "PaidTermRecorded"));
        Assert.DoesNotContain("149900", JsonSerializer.Serialize(history), StringComparison.Ordinal);

        var firstShop = await ItemsAsync(support, TimelinePath(account, first.ShopId));
        Assert.Equal(["PaidTermRecorded", "ShopClosed", "SuspensionRecorded"], firstShop.Select(Kind).Order());
        Assert.DoesNotContain(firstShop, row => Id(row) == shopOnly);
        Assert.All(await ItemsAsync(security, TimelinePath(account)), row => Assert.Equal("Restriction", Family(row)));
        var commercial = await ItemsAsync(billing, TimelinePath(account));
        Assert.DoesNotContain(commercial, row => Family(row) == "Restriction");
        Assert.All(commercial.Where(row => Kind(row) == "PaidTermRecorded"),
            row => Assert.Equal(149900, row.GetProperty("commercial").GetProperty("pricePaise").GetInt64()));

        await AssertFencedTraversalAsync(fixture, support, account, clock.Now, history.Length);
        await AssertRosterRestartAsync(fixture, support, first, account);
    }

    /// <summary>Tied timestamps page without holes or repeats; later facts wait, a backdated one forces a restart.</summary>
    private static async Task AssertFencedTraversalAsync(
        EntitlementDeliveryFixture fixture,
        SessionRefreshCookieBrowser admin,
        Guid account,
        DateTimeOffset now, int existing)
    {
        var tied = now.AddDays(-1).AddTicks(1230);
        await SeedPaidFactsAsync(fixture, account, tied, TiedTerms);
        var (page, cursor) = await PageAsync(admin, TimelinePath(account, query: "limit=40"));
        var seen = new List<Guid>(page.Select(Id));
        await SeedPaidFactsAsync(fixture, account, now.AddDays(1), 1);
        while (cursor is not null)
        {
            (page, cursor) = await PageAsync(admin, TimelinePath(account, query: After(cursor, 40)));
            seen.AddRange(page.Select(Id));
        }
        Assert.Equal(existing + TiedTerms, seen.Count);
        Assert.Equal(seen.Count, seen.Distinct().Count());

        var (restarted, next) = await PageAsync(admin, TimelinePath(account, query: "limit=40"));
        Assert.Equal(now.AddDays(1), restarted[0].GetProperty("recordedAt").GetDateTimeOffset());
        Assert.Equal(tied, restarted.Last().GetProperty("recordedAt").GetDateTimeOffset());
        foreach (var wrong in new[] { TimelinePath(account, Guid.NewGuid(), After(next!)),
                     OverviewPath(account, query: After(next!)),
                     TimelinePath(Guid.NewGuid(), query: After(next!)) })
        {
            using var refused = await admin.SendAsync(HttpMethod.Get, wrong);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }
        await SeedPaidFactsAsync(fixture, account, tied.AddHours(-1), 1);
        using var changed = await admin.SendAsync(HttpMethod.Get, TimelinePath(account, query: After(next!, 40)));
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal("Reporting.Restart", await CatalogueAdminFixture.CodeAsync(changed));
    }

    /// <summary>The overview binds its traversal to the bound roster; a new affiliation restarts it.</summary>
    private static async Task AssertRosterRestartAsync(
        EntitlementDeliveryFixture fixture,
        SessionRefreshCookieBrowser admin,
        AccessStatusFixture.Merchant payer,
        Guid account)
    {
        var (page, cursor) = await PageAsync(admin, OverviewPath(account, query: "limit=1"));
        Assert.Single(page);
        Assert.NotNull(cursor);
        await OpenPaidShopAsync(fixture, payer, account);
        using var changed = await admin.SendAsync(HttpMethod.Get, OverviewPath(account, query: After(cursor, 1)));
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal("Reporting.Restart", await CatalogueAdminFixture.CodeAsync(changed));
    }

    private static string After(string cursor, int? limit = null) =>
        (limit is { } size ? $"limit={size}&" : "") + "after=" + Uri.EscapeDataString(cursor);

    private static Task SeedPaidFactsAsync(EntitlementDeliveryFixture fixture, Guid account, DateTimeOffset recordedAt, int count)
    {
        var at = recordedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.ffffff", CultureInfo.InvariantCulture) + "+00";
        return LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            WITH t AS (SELECT gen_random_uuid() AS term_id FROM generate_series(1, {count})),
            c AS (
                INSERT INTO subscription_coverage_terms (term_id, account_id, mode, capacity, starts_at, ends_at)
                SELECT term_id, '{account:D}', 'Independent', 1, '2026-10-31 18:30:00+00', '2026-11-30 18:30:00+00' FROM t
                RETURNING term_id)
            INSERT INTO subscription_term_facts (term_id, account_id, basis, billing_period, anchor_local, time_zone,
                period_ordinal, calendar_version, access_policy_version, member_allowance, price_paise, currency,
                plan_version_id, source_reference, development_fixture, recorded_at)
            SELECT term_id, '{account:D}', 'Paid', 'Month', '2026-11-01 00:00:00', 'Asia/Kolkata', 0,
                '{BillingCalendar.Version}', '{GracePolicy.Version}', 5, 149900, 'INR', NULL, 'local-fixture-access-timeline', true, '{at}'
            FROM c
            """);
    }

    private static async Task<(JsonElement[] Items, string? Next)> PageAsync(SessionRefreshCookieBrowser admin, string path)
    {
        var body = await ReadAsync(await admin.SendAsync(HttpMethod.Get, path));
        var next = body.GetProperty("nextCursor");
        return ([.. body.GetProperty("items").EnumerateArray()], next.ValueKind == JsonValueKind.String ? next.GetString() : null);
    }

    private static async Task<JsonElement[]> ItemsAsync(
        SessionRefreshCookieBrowser admin,
        string path) => (await PageAsync(admin, path)).Items;

    private static JsonElement Single(JsonElement[] rows, string kind, Guid id) =>
        Assert.Single(rows, row => Kind(row) == kind && Id(row) == id);

    private static Guid Id(JsonElement row) => row.GetProperty("sourceId").GetGuid();

    private static string? Kind(JsonElement row) => row.GetProperty("kind").GetString();

    private static string? Family(JsonElement row) => row.GetProperty("family").GetString();
}
