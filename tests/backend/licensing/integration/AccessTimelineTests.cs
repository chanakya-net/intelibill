using System.Globalization;
using System.Net;
using System.Text.Json;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// AccessTimeline: provider overview and account timeline over licensing-owned facts only. Real PostgreSQL, real provider
/// sessions and grants, signed loopback delivery and a fixed status clock separate from session clocks.
/// </summary>
public sealed partial class AccessTimelineTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    private static readonly Dictionary<string, string[]> Expected = new()
    {
        ["support"] = ["Access", "Restrictions", "Closures", "Devices", "Propagation"],
        ["billing"] = ["Access", "Commercial", "Finance", "Closures", "Propagation"],
        ["licensing-manager"] = ["Access", "Commercial", "CoverageReview", "Closures", "Devices", "Propagation"],
        ["security-administrator"] = ["Restrictions", "Devices", "Propagation"],
    };

    private static readonly (string Partition, string Field)[] ItemFields =
    [
        ("Access", "access"), ("Restrictions", "restrictions"), ("Closures", "closure"), ("Devices", "devices"),
        ("Propagation", "propagation"),
    ];

    [Fact]
    public async Task ProviderReadUsesLivePartitionsForBothRoutes()
    {
        await using var fixture = await StartAsync();
        var (owner, account) = await OpenPaidShopAsync(fixture);
        using var anonymous = fixture.Hosts.Licensing.CreateClient();
        foreach (var path in Paths(account))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        }

        using var platform = await SignInPlatformAsync(fixture);
        foreach (var path in Paths(account))
        {
            using var denied = await platform.SendAsync(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("Reporting.AccessDenied", await CatalogueAdminFixture.CodeAsync(denied));
        }

        foreach (var (role, partitions) in Expected)
        {
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            using var admin = await SignInRoleAsync(fixture, platform, role, $"access-timeline-{role}@example.test");
#pragma warning restore CA2000
            await AssertPartitionsAsync(admin, account, owner.ShopId, partitions);
            await AssertUnrelatedScopesAsync(admin, account, owner.ShopId);
        }
        await AssertDowngradeDuringBlockedReadAsync(fixture, platform, account);
    }

    [Fact]
    public void WireContractNamesEverySectionAndField()
    {
        using var contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(ProjectPaths.Root,
            "tests/contracts/licensing/access-reporting-v1.json")));
        var partitions = contract.RootElement.GetProperty("partitions");
        foreach (var (role, expected) in Expected)
        {
            Assert.Equal(expected, partitions.GetProperty(role).EnumerateArray().Select(item => item.GetString()));
        }

        var fields = contract.RootElement.GetProperty("shopFields");
        foreach (var (partition, field) in ItemFields)
        {
            Assert.Equal(field, fields.GetProperty(partition).GetString());
        }
    }

    private static async Task AssertPartitionsAsync(SessionRefreshCookieBrowser admin, Guid account, Guid shop, string[] partitions)
    {
        using var response = await admin.SendAsync(HttpMethod.Get, OverviewPath(account));
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var overview = await ReadAsync(response);
        AssertFields(overview, "overviewFields", []);
        Assert.Equal(partitions, overview.GetProperty("partitions").EnumerateArray().Select(item => item.GetString()));
        var item = Assert.Single(overview.GetProperty("items").EnumerateArray());
        Assert.Equal(shop, item.GetProperty("shopId").GetGuid());
        // Without the agreement and closure sections an unblocked shop is not called Allowed.
        var known = partitions.Contains("Access") && partitions.Contains("Closures");
        Assert.Equal(known ? "Allowed" : "Unknown", item.GetProperty("trading").GetString());
        foreach (var (partition, field) in ItemFields)
        {
            Assert.True(partitions.Contains(partition) == item.TryGetProperty(field, out _), $"{field}: {item}");
        }

        AssertSectionFields(item, partitions);
        var commercial = partitions.Contains("Commercial");
        Assert.Equal(commercial, overview.GetRawText().Contains("149900", StringComparison.Ordinal));

        var timeline = await ReadAsync(await admin.SendAsync(HttpMethod.Get, TimelinePath(account)));
        AssertFields(timeline, "timelineFields", []);
        Assert.Equal(partitions, timeline.GetProperty("partitions").EnumerateArray().Select(entry => entry.GetString()));
        var rows = timeline.GetProperty("items").EnumerateArray().ToArray();
        var families = rows.Select(row => row.GetProperty("family").GetString()).ToHashSet();
        Assert.Equal(partitions.Contains("Access"), families.Contains("Commercial"));
        Assert.All(rows, row => AssertTimelineItemFields(row, commercial));
        Assert.Equal(commercial, timeline.GetRawText().Contains("149900", StringComparison.Ordinal));
    }

    /// <summary>Every nested section names exactly its contract fields; commercial detail only with Commercial.</summary>
    private static void AssertSectionFields(JsonElement item, string[] partitions)
    {
        var commercial = partitions.Contains("Commercial");
        if (item.TryGetProperty("access", out var access))
        {
            AssertFields(access, "accessFields", [], commercial ? ["commercial"] : []);
        }

        if (item.TryGetProperty("propagation", out var propagation))
        {
            AssertFields(propagation, "propagationFields", []);
        }

        if (item.TryGetProperty("devices", out var devices))
        {
            AssertFields(devices, "deviceFields", []);
        }

        if (item.TryGetProperty("closure", out var closure))
        {
            AssertFields(closure, "closureFields", []);
        }
    }

    private static void AssertTimelineItemFields(JsonElement row, bool commercial)
    {
        var names = row.EnumerateObject().Select(field => field.Name).ToHashSet();
        var required = Contract("timelineItemFields");
        var optional = Contract("timelineItemOptionalFields");
        Assert.Superset(required.ToHashSet(), names);
        Assert.Subset(required.Concat(optional).ToHashSet(), names);
        if (!commercial)
        {
            Assert.DoesNotContain("commercial", names);
        }
    }

    private static async Task AssertUnrelatedScopesAsync(SessionRefreshCookieBrowser admin, Guid account, Guid shop)
    {
        var stranger = Guid.NewGuid();
        foreach (var path in new[] { OverviewPath(stranger), TimelinePath(stranger), OverviewPath(account, stranger),
                     TimelinePath(account, stranger), OverviewPath(stranger, shop) })
        {
            using var missing = await admin.SendAsync(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.Equal("Reporting.NotFound", await CatalogueAdminFixture.CodeAsync(missing));
        }
        foreach (var query in new[] { "?limit=0", "?limit=101", "?after=not-a-cursor" })
        {
            foreach (var path in Paths(account))
            {
                using var invalid = await admin.SendAsync(HttpMethod.Get, path + query);
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                Assert.Equal("Reporting.InvalidPage", await CatalogueAdminFixture.CodeAsync(invalid));
            }
        }
    }

    /// <summary>A grant narrowed while the read waits on the identity lock is honoured by that same read.</summary>
    private static async Task AssertDowngradeDuringBlockedReadAsync(
        EntitlementDeliveryFixture fixture,
        SessionRefreshCookieBrowser platform,
        Guid account)
    {
        using var billing = await SignInRoleAsync(fixture, platform, "billing", "access-timeline-race@example.test");
        var owner = fixture.Hosts.LicensingOwner;
        await using var gate = new NpgsqlConnection(owner.ConnectionString);
        await gate.OpenAsync();
        await using var monitor = new NpgsqlConnection(owner.ConnectionString);
        await monitor.OpenAsync();
        var identity = (Guid)(await LicensingPostgreSqlFixture.ReadScalarAsync(owner,
            "SELECT id FROM admin_identities WHERE email = 'ACCESS-TIMELINE-RACE@EXAMPLE.TEST'"))!;
        await using var barrier = await gate.BeginTransactionAsync();
        await AccessStatusTests.HoldRowAsync(barrier, "SELECT id FROM admin_identities WHERE id = $1 FOR UPDATE", identity);
        var read = billing.SendAsync(HttpMethod.Get, OverviewPath(account));
        await AccessStatusTests.WaitForStatusLocksAsync(monitor, "%admin_identities%FOR SHARE%", read);
        await using (var update = new NpgsqlCommand("UPDATE admin_identities SET capabilities = 1 WHERE id = $1", gate, barrier))
        {
            update.Parameters.AddWithValue(identity);
            Assert.Equal(1, await update.ExecuteNonQueryAsync());
        }
        await barrier.CommitAsync();
        var narrowed = await ReadAsync(await read);
        Assert.Equal(Expected["support"], narrowed.GetProperty("partitions").EnumerateArray().Select(item => item.GetString()));
        Assert.DoesNotContain("149900", narrowed.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>The response names exactly the contract's fields, apart from sections this grant omits.</summary>
    private static void AssertFields(JsonElement body, string name, string[] omitted, string[]? added = null)
    {
        var expected = Contract(name).Except(omitted).Concat(added ?? []);
        Assert.Equal(expected.Order(), body.EnumerateObject().Select(field => field.Name).Order());
    }

    private static string[] Contract(string name)
    {
        using var contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(ProjectPaths.Root,
            "tests/contracts/licensing/access-reporting-v1.json")));
        return [.. contract.RootElement.GetProperty(name).EnumerateArray().Select(item => item.GetString()!)];
    }

    internal static string OverviewPath(Guid account, Guid? shop = null, string query = "") =>
        $"/api/admin/accounts/{account:D}/access-overview" + Query(shop, query);

    internal static string TimelinePath(Guid account, Guid? shop = null, string query = "") =>
        $"/api/admin/accounts/{account:D}/timeline" + Query(shop, query);

    private static string Query(Guid? shop, string query) =>
        shop is { } id ? $"?shop={id:D}" + (query.Length > 0 ? "&" + query : "") : query.Length > 0 ? "?" + query : "";

    private static string[] Paths(Guid account) => [OverviewPath(account), TimelinePath(account)];

    /// <summary>Closure and provider console share wall time in production; align the fixture clocks first.</summary>
    internal static Task<SessionRefreshCookieBrowser> SignInPlatformAsync(EntitlementDeliveryFixture fixture)
    {
        var catalogue = fixture.Trial.Catalogue;
        var offset = fixture.AuthClock.GetUtcNow() - catalogue.Clock.GetUtcNow();
        if (offset > TimeSpan.Zero)
        {
            catalogue.Clock.Advance(offset);
        }

        return catalogue.SignInOwnerAsync();
    }

    /// <summary>An operator holding exactly <paramref name="role"/>, signed in through password and TOTP.</summary>
    internal static async Task<SessionRefreshCookieBrowser> SignInRoleAsync(
        EntitlementDeliveryFixture fixture,
        SessionRefreshCookieBrowser platform,
        string role,
        string email)
    {
        var catalogue = fixture.Trial.Catalogue;
        var seed = await catalogue.EnrollOperatorAsync(platform, email);
        await CatalogueAdminFixture.GrantAsync(platform, email, role);
        var admin = await catalogue.SignInOperatorAsync(seed, email);
        if (fixture.Transport.LeaseClock.Now < catalogue.Clock.GetUtcNow())
        {
            fixture.Transport.LeaseClock.Now = catalogue.Clock.GetUtcNow();
        }

        return admin;
    }

    private Task<EntitlementDeliveryFixture> StartAsync(bool countAllTraffic = false) =>
        EntitlementDeliveryFixture.StartAsync(
            database,
            businessClock: new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() },
            countAllTraffic: countAllTraffic);

    /// <summary>A trading shop on its own account with one seeded paid month covering the status clock.</summary>
    internal static async Task<(Merchant Owner, Guid Account)> OpenPaidShopAsync(EntitlementDeliveryFixture fixture, Merchant? payer = null,
        Guid? existing = null)
    {
        var owner = await CreateTradingShopAsync(fixture.Hosts);
        var account = existing ?? await CreateAccountAsync((payer ?? owner).Client);
        var anchor = MonthAnchor(fixture.Hosts.StatusClock.Now);
        var term = await SeedTermAsync(fixture.Hosts, account, new TermSeed(anchor.ToUniversalTime(),
            anchor.AddMonths(1).ToUniversalTime(), AnchorLocal: anchor.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
        await EntitlementDeliveryFixture.LinkAsync(account, payer ?? owner, owner, term);
        await fixture.DrainAsync(source: true);
        return (owner, account);
    }

    internal static DateTimeOffset MonthAnchor(DateTimeOffset at)
    {
        var local = at.ToOffset(TimeSpan.FromHours(5.5));
        return new(local.Year, local.Month, 1, 0, 0, 0, local.Offset);
    }

    internal static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            return await AccessStatusFixture.ReadAsync(response);
        }
    }
}
