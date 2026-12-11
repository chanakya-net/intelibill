using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Intelibill.Licensing.Application.Bootstrap;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Pins the order of checks on routes behind origin and CSRF gates and PostgreSQL rate budgets: for a foreign
/// origin, a missing proof and a valid proof, each with a malformed body, the answer and whether each budget was
/// charged stay as recorded in <c>wire-contracts/scenarios/GatedRouteCheckOrder.json</c>.
/// </summary>
public sealed class GatedRouteCheckOrderTests(LicensingPostgreSqlFixture database, GatedRouteCheckOrderTests.Goldens goldens)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<GatedRouteCheckOrderTests.Goldens>
{
    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens Store { get; } = new("GatedRouteCheckOrder");

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }

    private const string OwnerEmail = "mfa-enrollment.owner@example.test";
    private const string ForeignOrigin = "https://attacker.example.test";
    private const string AdminCsrf = "X-Admin-CSRF";
    private const string BootstrapCsrf = "X-Bootstrap-CSRF";
    private const string SignInContext = "/api/admin/auth/sign-in/context";
    private static readonly Guid Target = new("0e0e0e0e-0000-4000-8000-000000000001");

    private sealed record GatedRoute(string Name, string Method, string Path, bool AsOwner, string ProofContext, string ProofHeader);

    // Refresh and sign-out come last: they rotate or end the owner's session.
    private static readonly GatedRoute[] Routes =
    [
        new("bootstrap", "POST", "/api/admin/auth/bootstrap", false, "/api/admin/auth/bootstrap/context", BootstrapCsrf),
        new("bootstrap-resume", "POST", "/api/admin/auth/bootstrap/enrollment/resume", false,
            "/api/admin/auth/bootstrap/context", BootstrapCsrf),
        new("invitation-issue", "POST", "/api/admin/invitations", true, "/api/admin/invitations/context", BootstrapCsrf),
        new("invitation-accept", "POST", "/api/admin/auth/invitation/accept", false,
            "/api/admin/auth/invitation/context", BootstrapCsrf),
        new("sign-in", "POST", "/api/admin/auth/sign-in", false, SignInContext, AdminCsrf),
        new("recovery-code", "POST", "/api/admin/auth/recovery/code", false, SignInContext, AdminCsrf),
        new("recovery-continue", "POST", "/api/admin/auth/recovery/continue", false, SignInContext, AdminCsrf),
        new("recovery-reset", "POST", "/api/admin/auth/recovery/reset", false, SignInContext, AdminCsrf),
        new("recovery-review", "POST", "/api/admin/recovery/resets", true, SignInContext, AdminCsrf),
        new("session-revoke", "POST", $"/api/admin/sessions/{Target:D}/revoke", true, SignInContext, AdminCsrf),
        new("capabilities", "PUT", $"/api/admin/users/{Target:D}/capabilities", true, SignInContext, AdminCsrf),
        new("plan-draft", "PUT", $"/api/admin/plans/{Target:D}/draft", true, SignInContext, AdminCsrf),
        new("trial-policy-draft", "PUT", "/api/admin/trial-policy/draft", true, SignInContext, AdminCsrf),
        new("plan-publish", "POST", $"/api/admin/plans/{Target:D}/versions/{Target:D}/publish", true, SignInContext, AdminCsrf),
        new("contact-verify", "POST", "/billing-contact/verify", false, SignInContext, AdminCsrf),
        new("refresh", "POST", "/api/admin/auth/refresh", true, SignInContext, AdminCsrf),
        new("sign-out", "POST", "/api/admin/auth/sign-out", true, SignInContext, AdminCsrf),
    ];

    [Fact]
    public async Task Gates_answer_and_charge_budgets_in_the_recorded_order()
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        var superuser = database.Bootstrap(runtime.Database);
        var clock = new OwnerBootstrapTests.TestClock();
        var settings = MfaEnrollmentTests.SignInMfaSettings();
        settings["AdminSessions:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var api = new LicensingApiFactory(runtime, clock: clock, settings: settings);
        var (enrollment, password, seed) = await MfaEnrollmentTests.EnrollSignInOwnerAsync(api, clock);
        enrollment.Dispose();
        using var owner = await AuditHistoryTests.SignInAsync(api, clock, OwnerEmail, password, seed);

        foreach (var route in Routes)
        {
            await MatchVariantsAsync(api, superuser, route, route.AsOwner ? owner : null, prefix: "");
        }
    }

    [Fact]
    public async Task Bootstrap_gates_answer_and_charge_budgets_in_the_recorded_order_before_the_owner_exists()
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        var superuser = database.Bootstrap(runtime.Database);
        var clock = new OwnerBootstrapTests.TestClock();
        var settings = MfaEnrollmentTests.SignInMfaSettings();
        settings["AdminSessions:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var api = new LicensingApiFactory(runtime, clock: clock, settings: settings);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var prepared = await scope.ServiceProvider.GetRequiredService<PrepareBootstrapAdminOperation>()
                .PrepareAsync(OwnerEmail, "GatedRouteCheckOrder-fixture", SessionRefreshCookieBrowser.Origin, false,
                    CancellationToken.None);
            Assert.False(prepared.IsError);
        }

        foreach (var route in Routes.Where(route => route.ProofHeader == BootstrapCsrf && !route.AsOwner))
        {
            await MatchVariantsAsync(api, superuser, route, owner: null, prefix: "prepared-unconsumed ");
        }
    }

    private async Task MatchVariantsAsync(LicensingApiFactory api, NpgsqlConnectionStringBuilder superuser, GatedRoute route,
        SessionRefreshCookieBrowser? owner, string prefix)
    {
        using var anonymous = new SessionRefreshCookieBrowser(AuditHistoryTests.RawClient(api));
        var browser = owner ?? anonymous;
        await MatchAsync(superuser, browser, route, prefix + "foreign-origin malformed-json", ForeignOrigin, proof: null);
        await MatchAsync(superuser, browser, route, prefix + "no-proof malformed-json", SessionRefreshCookieBrowser.Origin,
            proof: null);
        var proof = await ProofAsync(browser, route.ProofContext);
        await MatchAsync(superuser, browser, route, prefix + "foreign-origin valid-proof malformed-json", ForeignOrigin, proof);
        await MatchAsync(superuser, browser, route, prefix + "valid-proof malformed-json", SessionRefreshCookieBrowser.Origin,
            proof);
    }

    private async Task MatchAsync(NpgsqlConnectionStringBuilder superuser, SessionRefreshCookieBrowser browser,
        GatedRoute route, string variant, string origin, string? proof)
    {
        var before = await BudgetsAsync(superuser);
        using var content = new ByteArrayContent(Encoding.UTF8.GetBytes("{\"broken\":"));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");
        using var response = await browser.SendAsync(new HttpMethod(route.Method), route.Path, content, proof, origin,
            route.ProofHeader);
        var after = await BudgetsAsync(superuser);
        var charged = new JsonObject();
        foreach (var (bucket, attempts) in after.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var delta = attempts - before.GetValueOrDefault(bucket);
            if (delta != 0)
            {
                charged[bucket] = delta;
            }
        }

        await goldens.Store.MatchAsync($"{route.Name} {variant}", response, new JsonObject { ["budgetsCharged"] = charged });
    }

    private static async Task<string?> ProofAsync(SessionRefreshCookieBrowser browser, string contextPath)
    {
        using var response = await browser.SendAsync(HttpMethod.Get, contextPath);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.TryGetProperty("requestToken", out var token) && token.ValueKind == JsonValueKind.String
            ? token.GetString()
            : null;
    }

    // Attempts per bucket: bootstrap, invitation and contact-proof budgets by id; sign-in budgets summed.
    private static async Task<Dictionary<string, long>> BudgetsAsync(NpgsqlConnectionStringBuilder superuser)
    {
        var budgets = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var connection = new NpgsqlConnection(superuser.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT 'bootstrap-bucket-' || id::text, attempts::bigint FROM public.bootstrap_rate_buckets
            UNION ALL
            SELECT 'sign-in-attempts', coalesce(sum(attempts), 0)::bigint FROM public.admin_sign_in_buckets
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            budgets[reader.GetString(0)] = reader.GetInt64(1);
        }

        return budgets;
    }
}
