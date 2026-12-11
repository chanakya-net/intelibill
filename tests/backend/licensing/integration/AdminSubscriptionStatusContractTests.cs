using System.Globalization;
using Intelibill.Licensing.Domain.Policies;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Golden answers for every provider status route (account status, closures, device permits, cancellation and
/// shop status): success for each capability, refusal without the capability, stale, signed-out and expired
/// sessions, an unknown account, a principal without session claims, an unknown session and unavailable storage.
/// Recorded in <c>wire-contracts/scenarios/AdminSubscriptionStatus.json</c>.
/// </summary>
public sealed class AdminSubscriptionStatusContractTests(
    LicensingPostgreSqlFixture database,
    AdminSubscriptionStatusContractTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<AdminSubscriptionStatusContractTests.Goldens>
{
    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Store { get; } = new("AdminSubscriptionStatus");

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }

    private sealed record Seeded(Guid Account, Guid Term, Guid Shop)
    {
        internal IEnumerable<(string Name, string Path)> Routes()
        {
            var root = $"/api/admin/accounts/{Account:D}";
            yield return ("status", root + "/status");
            yield return ("closures", root + "/closures");
            yield return ("device-permits", root + "/device-permits");
            yield return ("cancellation", $"{root}/subscriptions/{Term:D}/cancellation");
            yield return ("shop-status", $"{root}/shops/{Shop:D}/status");
        }
    }

    [Fact]
    public async Task Status_routes_answer_each_caller_as_recorded()
    {
        using var signing = await BillingDelegationFixture.CreateAsync(database);
        await using var fixture = await CatalogueAdminFixture.StartAsync(database, signing.LicensingSettings());
        var seeded = await SeedCoverageAsync(fixture);

        string seed;
        using (var owner = await fixture.SignInOwnerAsync())
        {
            await MatchAllAsync(owner, seeded, "owner-without-status-capability");
            seed = await fixture.EnrollOperatorAsync(owner);
        }

        await fixture.GrantAsync(AuditHistoryTests.Invitee, "support");
        using var support = await fixture.SignInOperatorAsync(seed);
        await MatchAllAsync(support, seeded, "support");
        await MatchAsync(support, "support unknown-account status", $"/api/admin/accounts/{Guid.NewGuid():D}/status");
        await MatchAsync(support, "support status after-cursor",
            $"/api/admin/accounts/{seeded.Account:D}/status?after={seeded.Term:D}");

        await fixture.GrantAsync(AuditHistoryTests.Invitee, "billing");
        await MatchAllAsync(support, seeded, "stale-capability");
        using var billing = await fixture.SignInOperatorAsync(seed);
        await MatchAllAsync(billing, seeded, "billing");

        var held = billing.SnapshotCookies();
        using (var signOut = await billing.SendAsync(HttpMethod.Post, "/api/admin/auth/sign-out",
                   csrf: await CatalogueAdminFixture.ProofAsync(billing)))
        {
            await goldens.Store.MatchAsync("billing sign-out", signOut);
        }

        using var signedOut = SessionRefreshCookieBrowser.FromSnapshot(AuditHistoryTests.RawClient(fixture.Api), held);
        await MatchAllAsync(signedOut, seeded, "signed-out");

        using var expiring = await fixture.SignInOperatorAsync(seed);
        fixture.Clock.Advance(TimeSpan.FromMinutes(16));
        await MatchAllAsync(expiring, seeded, "expired-access");
    }

    [Fact]
    public async Task Status_routes_answer_principals_the_session_store_does_not_back_as_recorded()
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        await using var api = new LicensingApiFactory(runtime, configure: ClaimsOnlyProviderSession.Use);
        using var client = AuditHistoryTests.RawClient(api);
        var seeded = new Seeded(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await MatchFixtureSessionAsync(client, seeded, ClaimsOnlyProviderSession.WithoutSessionClaims);
        await MatchFixtureSessionAsync(client, seeded, ClaimsOnlyProviderSession.UnknownSession);
    }

    [Fact]
    public async Task Status_routes_answer_unavailable_storage_as_recorded()
    {
        var unreachable = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = 1,
            Database = "fixture",
            Username = "fixture",
            Password = "fixture",
        };
        await using var api = new LicensingApiFactory(unreachable, configure: ClaimsOnlyProviderSession.Use);
        using var client = AuditHistoryTests.RawClient(api);
        var seeded = new Seeded(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        foreach (var (name, path) in seeded.Routes())
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
            request.Headers.Add(ClaimsOnlyProviderSession.Header, ClaimsOnlyProviderSession.UnknownSession);
            using var response = await client.SendAsync(request);
            await goldens.Store.MatchAsync("storage-unavailable " + name, response);
        }
    }

    private async Task MatchFixtureSessionAsync(HttpClient client, Seeded seeded, string kind)
    {
        foreach (var (name, path) in seeded.Routes())
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
            request.Headers.Add(ClaimsOnlyProviderSession.Header, kind);
            using var response = await client.SendAsync(request);
            await goldens.Store.MatchAsync(kind + " " + name, response);
        }
    }

    private async Task MatchAllAsync(SessionRefreshCookieBrowser browser, Seeded seeded, string caller)
    {
        foreach (var (name, path) in seeded.Routes())
        {
            await MatchAsync(browser, caller + " " + name, path);
        }
    }

    private async Task MatchAsync(SessionRefreshCookieBrowser browser, string caseName, string path)
    {
        using var response = await browser.SendAsync(HttpMethod.Get, path);
        await goldens.Store.MatchAsync(caseName, response);
    }

    private static async Task<Seeded> SeedCoverageAsync(CatalogueAdminFixture fixture)
    {
        var anchor = new BillingAnchor(BillingCalendar.LocalStart(fixture.Clock.GetUtcNow().AddDays(-10)),
            BillingCalendar.Zone, BillingPeriod.Month);
        var (starts, ends) = BillingCalendar.Period(anchor, 0);
        var (account, payer) = await SeedAccountAsync(fixture.Superuser);
        var term = await SeedTermAsync(fixture.Superuser, account, new TermSeed(starts, ends,
            AnchorLocal: anchor.LocalStart.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
        var shop = Guid.NewGuid();
        await AffiliateAsync(fixture.Superuser, account, payer, shop, Guid.NewGuid(), term, starts, ends);
        return new Seeded(account, term, shop);
    }
}
