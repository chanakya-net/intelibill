namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ProviderIdentityContractTests
{
    private const string SignInPath = "/api/admin/auth/sign-in";
    private const string RefreshPath = "/api/admin/auth/refresh";
    private const string SignOutPath = "/api/admin/auth/sign-out";
    private const string SessionsPath = "/api/admin/sessions";

    [Fact]
    public async Task Sign_in_refresh_and_reuse_answer_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("ProviderSignIn");
        await using var console = await StartAsync();
        using var browser = console.Browser();
        console.Clock.Advance(TimeSpan.FromSeconds(30));

        var csrf = await TokenAsync(goldens, "sign-in context", browser, SignInPath + "/context");
        await MatchAsync(goldens, "sign-in refused", await browser.SendAsync(HttpMethod.Post, SignInPath,
            new { email = OwnerEmail, password = "Wrong-password-0000", otp = "000000" }, csrf));
        await MatchAsync(goldens, "sign-in too large", await browser.SendAsync(HttpMethod.Post, SignInPath, Oversized(4097), csrf));
        await MatchAsync(goldens, "sign-in", await browser.SendAsync(HttpMethod.Post, SignInPath, new
        {
            email = OwnerEmail, password = console.Password, otp = MfaEnrollmentTests.SignInOtp(console.Seed, console.Clock.GetUtcNow()),
        }, csrf));
        await MatchAsync(goldens, "session", await browser.SendAsync(HttpMethod.Get, "/api/admin/auth/session"));

        using var stolen = browser.Fork(AuditHistoryTests.RawClient(console.Api));
        console.Clock.Advance(TimeSpan.FromMinutes(1));
        await MatchAsync(goldens, "refresh", await browser.SendAsync(HttpMethod.Post, RefreshPath, null, csrf));
        await MatchAsync(goldens, "refresh reused", await stolen.SendAsync(HttpMethod.Post, RefreshPath, null, csrf));
        await MatchAsync(goldens, "refresh after reuse", await browser.SendAsync(HttpMethod.Post, RefreshPath, null, csrf));
    }

    [Fact]
    public async Task Sign_in_throttles_an_account_after_five_attempts_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("ProviderSignIn");
        await using var console = await StartAsync();
        using var browser = console.Browser();
        var csrf = await CatalogueAdminFixture.ProofAsync(browser);
        var attempt = new { email = "unknown.admin@example.test", password = "Wrong-password-0000", otp = "000000" };

        for (var count = 0; count < 5; count++)
            (await browser.SendAsync(HttpMethod.Post, SignInPath, attempt, csrf)).Dispose();
        await MatchAsync(goldens, "sign-in throttled", await browser.SendAsync(HttpMethod.Post, SignInPath, attempt, csrf));
    }

    [Fact]
    public async Task Device_sessions_and_sign_out_answer_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("ProviderSignIn");
        await using var console = await StartAsync();
        using var current = await console.OwnerAsync();
        using var other = await console.OwnerAsync();
        var csrf = await CatalogueAdminFixture.ProofAsync(current);

        await MatchAsync(goldens, "sessions", await current.SendAsync(HttpMethod.Get, SessionsPath));
        var unknown = new Guid("0e0e0e0e-0000-4000-8000-0000000000aa");
        await MatchAsync(goldens, "revoke unknown session", await current.SendAsync(HttpMethod.Post,
            $"{SessionsPath}/{unknown:D}/revoke", new { reason = "device-unused" }, csrf));
        await MatchAsync(goldens, "revoke other session", await current.SendAsync(HttpMethod.Post,
            $"{SessionsPath}/{await SessionIdAsync(other):D}/revoke", new { reason = "device-unused" }, csrf));
        await MatchAsync(goldens, "revoke own session", await current.SendAsync(HttpMethod.Post,
            $"{SessionsPath}/{await SessionIdAsync(current):D}/revoke", new { reason = "device-unrecognized" }, csrf));

        using var leaving = await console.OwnerAsync();
        await MatchAsync(goldens, "sign-out", await leaving.SendAsync(HttpMethod.Post, SignOutPath, null,
            await CatalogueAdminFixture.ProofAsync(leaving)));
    }

    [Fact]
    public async Task Sign_in_without_a_session_key_answers_as_recorded()
    {
        await using var goldens = new ScenarioGoldens("ProviderSignIn");
        await using var console = await StartAsync(sessions: false);
        using var browser = console.Browser();

        await MatchAsync(goldens, "unconfigured sign-in context", await browser.SendAsync(HttpMethod.Get, SignInPath + "/context"));
        await MatchAsync(goldens, "unconfigured sign-in", await browser.SendAsync(HttpMethod.Post, SignInPath, new { }));
        await MatchAsync(goldens, "unconfigured refresh", await browser.SendAsync(HttpMethod.Post, RefreshPath));
        await MatchAsync(goldens, "unconfigured sign-out", await browser.SendAsync(HttpMethod.Post, SignOutPath));
    }

    private static async Task<Guid> SessionIdAsync(SessionRefreshCookieBrowser browser)
    {
        using var response = await browser.SendAsync(HttpMethod.Get, "/api/admin/auth/session");
        using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return Guid.Parse(body.RootElement.GetProperty("sessionId").GetString()!);
    }
}
