using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Intelibill.Domain.Enums;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Golden success answers for the provider reads that had only refusals recorded: the provider cancellation detail,
/// access reporting (overview, timeline, money, finance and access attention), the provider billing lookups and the
/// merchant order lookup as licensing answers it. Also pins the cursor boundaries and page limits of the paged reads,
/// and a capability that changes between two reads of one session. Recorded in
/// <c>wire-contracts/scenarios/ProviderReads.json</c>.
/// </summary>
public sealed partial class ProviderReadsContractTests(LicensingPostgreSqlFixture database, ProviderReadsContractTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<ProviderReadsContractTests.Goldens>
{
    private const string Finance = "/api/admin/attention/finance";
    private const string Attention = "/api/admin/attention/access";

    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Store { get; } = new("ProviderReads");

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }

    private sealed record Seeded(Guid Account, Guid Term, Guid Shop);

    [Fact]
    public async Task Provider_reads_answer_each_caller_as_recorded()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, observeDelegation: true,
            businessClock: new BillingDelegationClock { Now = BillingAccountsFixture.WholeSecondNow() });
        var seeded = await SeedCancelledTermAsync(fixture);
        // The SQL report checks read the session against this clock, as the access attention tests do.
        AccessAttentionTests.AlignCredentialClock(fixture);
        using var platform = await AccessTimelineTests.SignInPlatformAsync(fixture);
        await MatchAsync(platform, "platform-owner overview", Overview(seeded));

        using var manager = await SignInRoleAsync(fixture, platform, CatalogueAdminFixture.Manager);
        await MatchAsync(manager, "manager cancellation", CancellationPath(seeded));
        await MatchReportsAsync(manager, "manager", seeded);
        var money = Money(fixture);
        await MatchAsync(manager, "manager money", money);
        await MatchPostAsync(manager, "manager lookup shops", $"/api/admin/accounts/{seeded.Account:D}/lookups/shops",
            new { purpose = "trial-extension", query = "" });

        using var billing = await SignInRoleAsync(fixture, platform, "billing");
        await MatchReportsAsync(billing, "billing", seeded);
        await MatchAsync(billing, "billing money", money);
        await MatchAsync(billing, "billing money limit-0", money + "&limit=0");
        await MatchAsync(billing, "billing money limit-101", money + "&limit=101");
        await MatchAsync(billing, "billing money unknown-cursor", money + "&after=not-a-cursor");
        await MatchAsync(billing, "billing finance-attention", Finance);
        await MatchAsync(billing, "billing finance-attention limit-0", Finance + "?limit=0");
        await MatchLookupsAsync(billing, seeded);

        using var support = await SignInRoleAsync(fixture, platform, "support");
        await MatchAsync(support, "support cancellation", CancellationPath(seeded));
        await MatchAsync(support, "support money", money);
        await CatalogueAdminFixture.GrantAsync(platform, Email("support"), "security-administrator");
        await MatchAsync(support, "stale-grant overview", Overview(seeded));
        await MatchAsync(support, "stale-grant money", money);
    }

    [Fact]
    public async Task Merchant_order_lookup_answers_the_merchant_as_recorded()
    {
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, observeDelegation: true);
        var owner = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await CreateAccountAsync(owner.Client);
        var answers = new List<JsonObject>();
        async Task ObserveAsync(HttpRequestMessage request, HttpResponseMessage response, CancellationToken ct)
        {
            if (request.RequestUri?.AbsolutePath.EndsWith("/lookups/orders", StringComparison.Ordinal) != true)
            {
                return;
            }

            await response.Content.LoadIntoBufferAsync(ct);
            answers.Add(await WireResponseSnapshot.CaptureAsync(response, body => Stabilize(body, [])));
        }
        fixture.Transport.ResponseObserved += ObserveAsync;

        using var page = await owner.Client.PostAsJsonAsync($"/api/billing/accounts/{account:D}/lookups/orders", new { query = "" });
        using var invalid = await owner.Client.PostAsJsonAsync(
            $"/api/billing/accounts/{account:D}/lookups/orders", new { query = "", after = "not-a-cursor" });
        fixture.Transport.ResponseObserved -= ObserveAsync;

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal(2, answers.Count);
        await goldens.Store.MatchAsync("merchant order-lookup", answers[0]);
        await goldens.Store.MatchAsync("merchant order-lookup unknown-cursor", answers[1]);
    }

    private async Task MatchReportsAsync(SessionRefreshCookieBrowser admin, string caller, Seeded seeded)
    {
        var overview = Overview(seeded);
        await MatchAsync(admin, caller + " overview", overview);
        var first = await MatchAsync(admin, caller + " overview limit-1", overview + "?limit=1");
        await MatchAsync(admin, caller + " overview next-page", overview + "?limit=1&after=" + Cursor(first, "nextCursor"));
        await MatchAsync(admin, caller + " overview limit-0", overview + "?limit=0");
        await MatchAsync(admin, caller + " overview limit-101", overview + "?limit=101");
        await MatchAsync(admin, caller + " overview unknown-cursor", overview + "?after=not-a-cursor");
        await MatchAsync(admin, caller + " overview shop", $"{overview}?shop={seeded.Shop:D}");
        var timeline = $"/api/admin/accounts/{seeded.Account:D}/timeline";
        await MatchAsync(admin, caller + " timeline", timeline);
        var line = await MatchAsync(admin, caller + " timeline limit-1", timeline + "?limit=1");
        if (Cursor(line, "nextCursor") is { } next)
        {
            await MatchAsync(admin, caller + " timeline next-page", timeline + "?limit=1&after=" + next);
        }

        await MatchAsync(admin, caller + " timeline unknown-cursor", timeline + "?after=not-a-cursor");
        await MatchAsync(admin, caller + " access-attention", Attention);
        await MatchAsync(admin, caller + " access-attention limit-0", Attention + "?limit=0");
        await MatchAsync(admin, caller + " access-attention unknown-cursor", Attention + "?after=not-a-cursor");
    }

    private async Task MatchLookupsAsync(SessionRefreshCookieBrowser billing, Seeded seeded)
    {
        var account = seeded.Account;
        await MatchPostAsync(billing, "billing lookup accounts", "/api/admin/lookups/billing-accounts",
            new { purpose = "manual-payment", query = "" });
        await MatchPostAsync(billing, "billing lookup accounts unknown-cursor", "/api/admin/lookups/billing-accounts",
            new { purpose = "manual-payment", query = "", after = "not-a-cursor" });
        await MatchPostAsync(billing, "billing lookup accounts denied-purpose", "/api/admin/lookups/billing-accounts",
            new { purpose = "suspension", query = "" });
        await MatchPostAsync(billing, "billing lookup orders", $"/api/admin/accounts/{account:D}/lookups/orders",
            new { purpose = "manual-payment", query = "" });
        await MatchPostAsync(billing, "billing lookup shops", $"/api/admin/accounts/{account:D}/lookups/shops",
            new { purpose = "trial-extension", query = "" });
        await MatchPostAsync(billing, "billing lookup descriptors", "/api/admin/lookups/descriptors",
            new { purpose = "money-report", targets = new[] { new { accountId = account, orderId = (Guid?)null } } });
        await MatchPostAsync(billing, "billing lookup descriptors too-many", "/api/admin/lookups/descriptors",
            new { purpose = "money-report", targets = Enumerable.Repeat(new { accountId = account }, 101).ToArray() });
    }

    /// <summary>Matches the answer and returns the cursors it handed out, before the record replaced their text.</summary>
    private async Task<Dictionary<string, string>> MatchAsync(SessionRefreshCookieBrowser browser, string caseName, string path)
    {
        using var response = await browser.SendAsync(HttpMethod.Get, path);
        var cursors = new Dictionary<string, string>(StringComparer.Ordinal);
        var answer = await WireResponseSnapshot.CaptureAsync(response, body => Stabilize(body, cursors));
        await goldens.Store.MatchAsync(caseName, answer);
        return cursors;
    }

    private async Task MatchPostAsync(SessionRefreshCookieBrowser browser, string caseName, string path, object body)
    {
        using var response = await ComplimentaryGrantFixture.PostAsync(browser, path, body);
        await goldens.Store.MatchAsync(caseName, await WireResponseSnapshot.CaptureAsync(response, body => Stabilize(body, [])));
    }

    /// <summary>
    /// Two shops on one account, each on a paid year that covers today; the first term has a saved cancellation at
    /// its end. Status is evaluated a minute after the fixture's clock, as the scheduled cancellation tests do.
    /// </summary>
    private static async Task<Seeded> SeedCancelledTermAsync(EntitlementDeliveryFixture fixture)
    {
        var owner = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var other = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await CreateAccountAsync(owner.Client);
        // Reports list shops in identifier order; the cancelled shop is always listed first.
        var (first, second) = string.CompareOrdinal(owner.ShopId.ToString("D"), other.ShopId.ToString("D")) < 0
            ? (owner, other) : (other, owner);
        var term = await SeedCurrentYearAsync(fixture, owner, account, first);
        await SeedCurrentYearAsync(fixture, owner, account, second);
        fixture.Hosts.StatusClock.Now = fixture.AuthClock.GetUtcNow().AddMinutes(1);
        var path = ScheduledCancellationTests.CancellationPath(account, term);
        var preview = await ScheduledCancellationFixture.PreviewAsync(owner, path);
        using var accepted = await owner.Client.PostAsJsonAsync(path, ScheduledCancellationTests.Accept(preview, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        return new Seeded(account, term, first.ShopId);
    }

    private static async Task<Guid> SeedCurrentYearAsync(EntitlementDeliveryFixture fixture, Merchant payer, Guid account,
        Merchant shop)
    {
        var year = fixture.AuthClock.GetUtcNow().ToOffset(TimeSpan.FromMinutes(330)).Year;
        var starts = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.FromMinutes(330));
        var ends = starts.AddYears(1).ToUniversalTime();
        var anchor = starts.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var term = await SeedTermAsync(fixture.Hosts, account, new TermSeed(starts.ToUniversalTime(), ends, Period: "Year",
            AnchorLocal: anchor));
        await AffiliateAsync(fixture.Hosts, account, payer.UserId, shop.ShopId, shop.UserId, term, starts.ToUniversalTime(), ends);
        return term;
    }

    private static Task<SessionRefreshCookieBrowser> SignInRoleAsync(EntitlementDeliveryFixture fixture,
        SessionRefreshCookieBrowser platform, string role) =>
        AccessTimelineTests.SignInRoleAsync(fixture, platform, role, Email(role));

    private static string Email(string role) => $"provider-reads-{role}@example.test";

    /// <summary>The money report for the thirty days around the fixture's clock.</summary>
    private static string Money(EntitlementDeliveryFixture fixture)
    {
        var now = fixture.AuthClock.GetUtcNow();
        var from = Uri.EscapeDataString(now.AddDays(-15).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        var to = Uri.EscapeDataString(now.AddDays(15).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        return $"/api/admin/reports/money?from={from}&to={to}&currency=INR";
    }

    private static string Overview(Seeded seeded) => $"/api/admin/accounts/{seeded.Account:D}/access-overview";

    private static string CancellationPath(Seeded seeded) =>
        $"/api/admin/accounts/{seeded.Account:D}/subscriptions/{seeded.Term:D}/cancellation";

    private static string? Cursor(Dictionary<string, string> cursors, string name) =>
        cursors.TryGetValue(name, out var raw) ? Uri.EscapeDataString(raw) : null;

    /// <summary>
    /// Cursors are sealed with per-run keys, business references are allocated at random, hashes digest random
    /// identifiers, and these reads run on the wall clock (their SQL checks the provider session against the database
    /// clock), so every instant depends on the run: their presence and place are the contract, their text is not. The
    /// raw cursors go to <paramref name="cursors"/> so a test can follow them.
    /// </summary>
    private static void Stabilize(JsonNode body, Dictionary<string, string> cursors)
    {
        if (body is not JsonObject root)
        {
            return;
        }

        foreach (var name in new[] { "nextCursor", "next" })
        {
            if (root[name] is JsonValue value && value.TryGetValue<string>(out var cursor))
            {
                cursors[name] = cursor;
                root[name] = "{cursor}";
            }
        }

        ReplaceVolatileValues(root);
    }

    private static void ReplaceVolatileValues(JsonNode? node)
    {
        if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                ReplaceVolatileValues(item);
            }

            return;
        }

        if (node is not JsonObject obj)
        {
            return;
        }

        foreach (var (name, value) in obj.ToArray())
        {
            if (Placeholder(name, value) is { } placeholder)
            {
                obj[name] = placeholder;
            }
            else
            {
                ReplaceVolatileValues(value);
            }
        }
    }

    private static string? Placeholder(string name, JsonNode? value)
    {
        if (value is not JsonValue text || !text.TryGetValue<string>(out var s))
        {
            return null;
        }

        if (Instant().IsMatch(s))
        {
            return "{instant}";
        }

        if (name.EndsWith("Hash", StringComparison.Ordinal))
        {
            return s.Length == 0 ? "" : "{hash}";
        }

        return Reference().IsMatch(s) ? Reference().Replace(s, match => match.Groups["kind"].Value + "-{reference}") : null;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex Instant();

    [GeneratedRegex("(?<kind>ACC|ORD|PAY|MAN|RCT)-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}")]
    private static partial Regex Reference();
}
