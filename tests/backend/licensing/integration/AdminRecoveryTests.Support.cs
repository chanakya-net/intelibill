using System.Net;
using System.Text.Json;
using Intelibill.Licensing.Application.AdminIdentities;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class MfaEnrollmentTests
{
    /// <summary>Bootstraps and enrolls the first owner, keeping the one-time recovery codes.</summary>
    internal static async Task<(string Password, string Seed, string[] Codes)> EnrollOwnerWithCodesAsync(
        LicensingApiFactory api, OwnerBootstrapTests.TestClock clock)
    {
        using var enrollment = Client(api);
        var password = "Fixture-" + Guid.NewGuid().ToString("N");
        await BootstrapAsync(enrollment, api, password);
        var csrf = await ReadMfaCsrfAsync(enrollment);
        var seed = await SetupSecretAsync(enrollment, csrf);
        using var response = await VerifyAsync(enrollment, csrf, AuthenticatorCode(seed, clock.GetUtcNow()));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var codes = body.RootElement.GetProperty("recoveryCodes").EnumerateArray().Select(code => code.GetString()!).ToArray();
        clock.Advance(TimeSpan.FromSeconds(30));
        return (password, seed, codes);
    }
}

public sealed partial class AdminRecoveryTests
{
    internal const string OwnerEmail = "mfa-enrollment.owner@example.test";
    private const string RecoveryCode = "/api/admin/auth/recovery/code";
    private const string RecoveryReset = "/api/admin/auth/recovery/reset";
    private const string Resets = "/api/admin/recovery/resets";
    private const string Session = "/api/admin/auth/session";
    private const string Refresh = "/api/admin/auth/refresh";
    private const string Business = "/api/admin/access";
    private const string Mfa = "/api/admin/auth/bootstrap/enrollment/mfa";
    private const string Resume = "/api/admin/auth/bootstrap/enrollment/resume";

    private async Task<Fixture> StartAsync(Action<IServiceCollection>? configure = null)
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        var clock = new OwnerBootstrapTests.TestClock();
        var settings = MfaEnrollmentTests.SignInMfaSettings();
        settings["AdminSessions:SigningKey"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var mailer = new AuditHistoryTests.FixtureMailer();
#pragma warning disable CA2000 // The host must survive setup and remain available to the fixture.
        var api = new LicensingApiFactory(runtime, clock: clock, settings: settings,
            configure: services =>
            {
                services.AddSingleton<IAdminInvitationMailer>(mailer);
                configure?.Invoke(services);
            });
#pragma warning restore CA2000
        var (password, seed, codes) = await MfaEnrollmentTests.EnrollOwnerWithCodesAsync(api, clock);
        return new(runtime, clock, api, mailer, password, seed, codes, settings);
    }

    internal sealed record Fixture(NpgsqlConnectionStringBuilder Runtime, OwnerBootstrapTests.TestClock Clock,
        LicensingApiFactory Api,
        AuditHistoryTests.FixtureMailer Mailer,
        string Password,
        string Seed,
        string[] Codes,
        Dictionary<string, string?> Settings)
        : IAsyncDisposable
    {
        internal SessionRefreshCookieBrowser Browser() => new(AuditHistoryTests.RawClient(Api));

        internal async Task<SessionRefreshCookieBrowser> OwnerAsync(string? seed = null)
        {
            Clock.Advance(TimeSpan.FromSeconds(30));
            return await AuditHistoryTests.SignInAsync(Api, Clock, OwnerEmail, Password, seed ?? Seed);
        }

        internal async Task<string> InviteeSeedAsync(SessionRefreshCookieBrowser owner)
        {
            await AuditHistoryTests.IssueAsync(owner, AuditHistoryTests.Invitee);
            using var enrollment = AuditHistoryTests.EnrollmentClient(Api);
            using var accepted = await AuditHistoryTests.AcceptAsync(enrollment, Mailer.Token);
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
            return await AuditHistoryTests.CompleteEnrollmentAsync(enrollment, Clock);
        }

        internal async Task<HttpStatusCode> SignInStatusAsync(string email, string password, string seed)
        {
            Clock.Advance(TimeSpan.FromSeconds(30));
            using var browser = Browser();
            using var response = await PostAsync(browser, "/api/admin/auth/sign-in",
                new { email, password, otp = MfaEnrollmentTests.SignInOtp(seed, Clock.GetUtcNow()) });
            return response.StatusCode;
        }

        internal Task<object?> ScalarAsync(string sql) => LicensingPostgreSqlFixture.ReadScalarAsync(Runtime, sql);

        public ValueTask DisposeAsync() => Api.DisposeAsync();
    }

    /// <summary>Posts with the provider sign-in CSRF proof and the exact provider origin.</summary>
    private static async Task<HttpResponseMessage> PostAsync(SessionRefreshCookieBrowser browser, string path, object body,
        string origin = SessionRefreshCookieBrowser.Origin)
    {
        using var context = await browser.SendAsync(HttpMethod.Get, "/api/admin/auth/sign-in/context");
        Assert.Equal(HttpStatusCode.OK, context.StatusCode);
        using var json = JsonDocument.Parse(await context.Content.ReadAsStringAsync());
        var response = await browser.SendAsync(HttpMethod.Post, path, body,
            json.RootElement.GetProperty("requestToken").GetString(), origin);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return response;
    }

    /// <summary>Completes authenticator enrollment with the enrollment cookie this browser holds.</summary>
    private static async Task<(string Seed, string[] Codes)> EnrollAsync(
        SessionRefreshCookieBrowser browser,
        OwnerBootstrapTests.TestClock clock)
    {
        var (seed, token) = await StartEnrollmentAsync(browser);
        using var verified = await browser.SendAsync(HttpMethod.Post, Mfa + "/verify",
            new { otp = MfaEnrollmentTests.SignInOtp(seed, clock.GetUtcNow()) }, token, csrfHeader: "X-Bootstrap-CSRF");
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
        using var body = JsonDocument.Parse(await verified.Content.ReadAsStringAsync());
        clock.Advance(TimeSpan.FromSeconds(30));
        return (seed, body.RootElement.GetProperty("recoveryCodes").EnumerateArray().Select(code => code.GetString()!).ToArray());
    }

    private static async Task<(string Seed, string? Token)> StartEnrollmentAsync(SessionRefreshCookieBrowser browser)
    {
        using var context = await browser.SendAsync(HttpMethod.Get, Mfa);
        Assert.Equal(HttpStatusCode.OK, context.StatusCode);
        using var csrf = JsonDocument.Parse(await context.Content.ReadAsStringAsync());
        var token = csrf.RootElement.GetProperty("requestToken").GetString();
        using var started = await browser.SendAsync(HttpMethod.Post, Mfa + "/start", new { }, token, csrfHeader: "X-Bootstrap-CSRF");
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        using var setup = JsonDocument.Parse(await started.Content.ReadAsStringAsync());
        return (setup.RootElement.GetProperty("setupSecret").GetString()!, token);
    }

    private static async Task<HttpStatusCode> StatusAsync(SessionRefreshCookieBrowser browser, HttpMethod method, string path)
    {
        if (method == HttpMethod.Get)
        {
            using var read = await browser.SendAsync(method, path);
            return read.StatusCode;
        }

        using var write = await PostAsync(browser, path, new { });
        return write.StatusCode;
    }

    private static async Task AssertEndedAsync(SessionRefreshCookieBrowser browser)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(browser, HttpMethod.Get, Session));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(browser, HttpMethod.Post, Refresh));
    }

    private static async Task<string> CodeOfAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("code").GetString()!;
    }

    private static void AssertNoSecrets(string text, params string[] secrets)
    {
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret.Replace("-", "", StringComparison.Ordinal), text, StringComparison.OrdinalIgnoreCase);
        }
    }
}
