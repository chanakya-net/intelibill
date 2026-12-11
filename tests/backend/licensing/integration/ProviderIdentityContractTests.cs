using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Bootstrap;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Golden answers of the provider identity routes, headers (every Set-Cookie with its attributes, cache and retry headers)
/// and bodies: bootstrap, authenticator enrollment, sign-in, refresh rotation and reuse, device sessions, sign-out,
/// invitations and recovery. Recorded in <c>wire-contracts/scenarios/Provider*.json</c>; refusals before the handler are
/// in the bad-input and gate-order files.
/// </summary>
public sealed partial class ProviderIdentityContractTests(
    LicensingPostgreSqlFixture database,
    ProviderIdentityContractTests.Goldens recorded)
    : IClassFixture<LicensingPostgreSqlFixture>, IClassFixture<ProviderIdentityContractTests.Goldens>
{
    public sealed class Goldens : IAsyncDisposable
    {
        internal ScenarioGoldens ProviderBootstrap { get; } = new("ProviderBootstrap");
        internal ScenarioGoldens ProviderSignIn { get; } = new("ProviderSignIn");
        internal ScenarioGoldens ProviderInvitations { get; } = new("ProviderInvitations");
        internal ScenarioGoldens ProviderRecovery { get; } = new("ProviderRecovery");

        public async ValueTask DisposeAsync()
        {
            await ProviderBootstrap.DisposeAsync();
            await ProviderSignIn.DisposeAsync();
            await ProviderInvitations.DisposeAsync();
            await ProviderRecovery.DisposeAsync();
        }
    }

    private const string OwnerEmail = AdminRecoveryTests.OwnerEmail;
    private const string Password = "Fixture-golden-password-0001";
    private const string BootstrapPath = "/api/admin/auth/bootstrap";
    private const string MfaPath = BootstrapPath + "/enrollment/mfa";
    private const string BootstrapCsrf = "X-Bootstrap-CSRF";

    [Fact]
    public async Task Bootstrap_and_authenticator_enrollment_answer_as_recorded()
    {
        var goldens = recorded.ProviderBootstrap;
        var clock = new OwnerBootstrapTests.TestClock();
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        await using var api = new LicensingApiFactory(runtime, clock: clock, settings: Settings());
        var proof = await PrepareAsync(api);
        using var browser = new SessionRefreshCookieBrowser(AuditHistoryTests.RawClient(api));

        var csrf = await TokenAsync(goldens, "context available", browser, BootstrapPath + "/context");
        await MatchAsync(goldens, "consume invalid proof", await PostAsync(browser, BootstrapPath, csrf,
            new { proofToken = "p1_not-a-proof", password = Password }));
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        await MatchAsync(goldens, "consume too large", await PostAsync(browser, BootstrapPath, csrf, Oversized(4097)));
#pragma warning restore CA2000
        await MatchAsync(goldens, "consume", await PostAsync(browser, BootstrapPath, csrf,
            new { proofToken = proof, password = Password }));
        await MatchAsync(goldens, "consume replayed", await PostAsync(browser, BootstrapPath, csrf,
            new { proofToken = proof, password = Password }));
        csrf = await TokenAsync(goldens, "context resumable", browser, BootstrapPath + "/context");
        await MatchAsync(goldens, "enrollment", await browser.SendAsync(HttpMethod.Get, BootstrapPath + "/enrollment"));

        await ResumeAsync(goldens, browser, csrf);
        await EnrollAuthenticatorAsync(goldens, browser, clock);
    }

    private static async Task ResumeAsync(ScenarioGoldens goldens, SessionRefreshCookieBrowser browser, string csrf)
    {
        const string resume = BootstrapPath + "/enrollment/resume";
        var wrong = new { email = OwnerEmail, password = "Wrong-password-0000" };
        await MatchAsync(goldens, "resume refused", await PostAsync(browser, resume, csrf, wrong));
        await MatchAsync(goldens, "resume", await PostAsync(browser, resume, csrf, new { email = OwnerEmail, password = Password }));
        // The resume budget holds five attempts in its window; the sixth is throttled before any credential check.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            (await PostAsync(browser, resume, csrf, wrong)).Dispose();
        }

        await MatchAsync(goldens, "resume throttled", await PostAsync(browser, resume, csrf, wrong));
    }

    private static async Task EnrollAuthenticatorAsync(
        ScenarioGoldens goldens, SessionRefreshCookieBrowser browser, OwnerBootstrapTests.TestClock clock)
    {
        var csrf = await TokenAsync(goldens, "mfa context", browser, MfaPath);
        using var started = await PostAsync(browser, MfaPath + "/start", csrf, new { });
        using var setup = JsonDocument.Parse(await started.Content.ReadAsStringAsync());
        var seed = setup.RootElement.GetProperty("setupSecret").GetString()!;
        await goldens.MatchAsync("mfa start", await WireResponseSnapshot.CaptureAsync(started));

        var wrong = MfaEnrollmentTests.SignInOtp(seed, clock.GetUtcNow().AddHours(-1));
        await MatchAsync(goldens, "mfa verify refused", await PostAsync(browser, MfaPath + "/verify", csrf, new { otp = wrong }));
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        await MatchAsync(goldens, "mfa verify too large", await PostAsync(browser, MfaPath + "/verify", csrf, Oversized(1025)));
#pragma warning restore CA2000
        var rejected = await PostAsync(browser, MfaPath + "/verify", "not-the-token", new { otp = wrong });
        await MatchAsync(goldens, "mfa verify rejected", rejected);
        var otp = MfaEnrollmentTests.SignInOtp(seed, clock.GetUtcNow());
        await MatchAsync(goldens, "mfa verify", await PostAsync(browser, MfaPath + "/verify", csrf, new { otp }));
    }

    private static async Task<string> PrepareAsync(LicensingApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var proof = await scope.ServiceProvider.GetRequiredService<PrepareBootstrapAdminOperation>()
            .PrepareAsync(OwnerEmail, "ProviderIdentity-fixture", SessionRefreshCookieBrowser.Origin, false, CancellationToken.None);
        Assert.False(proof.IsError);
        return proof.Value.Value;
    }

    /// <summary>A started provider console: the first owner enrolled with its recovery codes, and a capturing mailer.</summary>
    private async Task<ProviderConsole> StartAsync(bool sessions = true)
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        var clock = new OwnerBootstrapTests.TestClock();
        var mailer = new AuditHistoryTests.FixtureMailer();
        var settings = Settings(sessions);
#pragma warning disable CA2000 // The host must survive setup and remain available to the fixture.
        var api = new LicensingApiFactory(runtime, clock: clock, settings: settings,
            configure: services => services.AddSingleton<IAdminInvitationMailer>(mailer));
#pragma warning restore CA2000
        var (password, seed, codes) = await MfaEnrollmentTests.EnrollOwnerWithCodesAsync(api, clock);
        return new(runtime, clock, api, mailer, password, seed, codes, settings);
    }

    private sealed record ProviderConsole(NpgsqlConnectionStringBuilder Runtime, OwnerBootstrapTests.TestClock Clock,
        LicensingApiFactory Api, AuditHistoryTests.FixtureMailer Mailer, string Password, string Seed, string[] Codes,
        Dictionary<string, string?> Settings) : IAsyncDisposable
    {
        internal SessionRefreshCookieBrowser Browser() => new(AuditHistoryTests.RawClient(Api), Clock, Seed);

        internal Task<SessionRefreshCookieBrowser> OwnerAsync()
        {
            Clock.Advance(TimeSpan.FromSeconds(30));
            return AuditHistoryTests.SignInAsync(Api, Clock, OwnerEmail, Password, Seed);
        }

        public ValueTask DisposeAsync() => Api.DisposeAsync();
    }

    private static Dictionary<string, string?> Settings(bool sessions = true)
    {
        var settings = MfaEnrollmentTests.SignInMfaSettings();
        if (sessions)
        {
            settings["AdminSessions:SigningKey"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        }

        return settings;
    }

    /// <summary>Records a context read and returns the request token it issued.</summary>
    private static async Task<string> TokenAsync(ScenarioGoldens goldens, string name, SessionRefreshCookieBrowser browser, string path)
    {
        using var response = await browser.SendAsync(HttpMethod.Get, path);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var token = body.RootElement.GetProperty("requestToken").GetString()!;
        await goldens.MatchAsync(name, await WireResponseSnapshot.CaptureAsync(response));
        return token;
    }

    private static Task<HttpResponseMessage> PostAsync(SessionRefreshCookieBrowser browser, string path, string csrf, object body) =>
        browser.SendAsync(HttpMethod.Post, path, body, csrf, csrfHeader: BootstrapCsrf);

    private static async Task MatchAsync(ScenarioGoldens goldens, string name, HttpResponseMessage response)
    {
        using (response)
        {
            await goldens.MatchAsync(name, await WireResponseSnapshot.CaptureAsync(response, StabilizeResetToken));
        }
    }

    /// <summary>A body over a route's limit: the declared length alone decides the answer.</summary>
    private static StringContent Oversized(int bytes) =>
        new("{\"padding\":\"" + new string('x', bytes) + "\"}", Encoding.UTF8, "application/json");

    /// <summary>A reviewed reset's one-use token is fresh per run; that it is a non-empty string is the contract.</summary>
    private static void StabilizeResetToken(JsonNode body)
    {
        if (body is JsonObject json && json["resetToken"] is JsonValue token && token.TryGetValue<string>(out var value)
            && value.Length > 0)
        {
            json["resetToken"] = "{secret}";
        }
    }
}
