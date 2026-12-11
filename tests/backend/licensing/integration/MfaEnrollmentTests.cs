using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Licensing.Application.Bootstrap;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class MfaEnrollmentTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    private const string Origin = "https://localhost";
    private const string Bootstrap = "/api/admin/auth/bootstrap";
    private const string Mfa = Bootstrap + "/enrollment/mfa";
    private const string Business = "/api/admin/access";
    private const string Invitations = "/api/admin/invitations/context";
    private const string Email = "mfa-enrollment.owner@example.test";

    [Fact]
    public async Task PasswordProof_OpensAuthenticatorSetupButCannotEnterBusinessApis()
    {
        var runtime = await NewDatabaseAsync();
        var clock = new OwnerBootstrapTests.TestClock();
        await using var api = new LicensingApiFactory(runtime, clock: clock, settings: MfaSettings());
        using var browser = Client(api);
        await AssertStatusAsync(browser, Business, HttpStatusCode.Unauthorized);
        await BootstrapAsync(browser, api);

        await AssertStatusAsync(browser, Business, HttpStatusCode.Forbidden);
        await AssertStatusAsync(browser, Invitations, HttpStatusCode.Unauthorized);
        var csrf = await ReadMfaCsrfAsync(browser);
        using var context = await StartAsync(browser, csrf);
        var setupSecret = context.RootElement.GetProperty("setupSecret").GetString();
        var otpauthUri = context.RootElement.GetProperty("otpauthUri").GetString();
        Assert.True(setupSecret is { Length: 32 });
        Assert.Equal(
            $"otpauth://totp/InteliBill%20Provider%20Console:{Uri.EscapeDataString(Email)}"
            + $"?secret={setupSecret}&issuer=InteliBill%20Provider%20Console&algorithm=SHA1&digits=6&period=30",
            otpauthUri);
    }

    private static Dictionary<string, string?> MfaSettings() => new()
    {
        ["AdminMfa:ActiveKeyId"] = "fixture",
        ["AdminMfa:Keys:fixture"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
    };

    private Task<NpgsqlConnectionStringBuilder> NewDatabaseAsync(LicensingSlotLease? slot = null)
    {
        var name = "mfa_enrollment_" + Guid.NewGuid().ToString("N");
        return database.CreateSignInDatabaseAsync(name, slot);
    }

    private static HttpClient Client(LicensingApiFactory api, bool handleCookies = true) =>
        api.CreateClient(new() { BaseAddress = new Uri(Origin), HandleCookies = handleCookies });

    private static async Task<string> BootstrapAsync(HttpClient client, LicensingApiFactory api, string? password = null)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var proof = await scope.ServiceProvider.GetRequiredService<PrepareBootstrapAdminOperation>()
            .PrepareAsync(Email, "MfaEnrollment-fixture", Origin, false, CancellationToken.None);
        Assert.False(proof.IsError);
        using var context = await client.GetFromJsonAsync<JsonDocument>(Path(Bootstrap + "/context"));
        var csrf = context!.RootElement.GetProperty("requestToken").GetString()!;
        using var response = await PostAsync(client, Bootstrap, csrf,
            new { proofToken = proof.Value.Value, password = password ?? "Fixture-" + Guid.NewGuid().ToString("N") });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return CookiePair(response, "Intelibill.Admin.BootstrapEnrollment");
    }

    private static async Task<string> ReadMfaCsrfAsync(HttpClient browser)
    {
        using var response = await browser.GetAsync(Path(Mfa));
        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"Pending enrollment should expose authenticator setup. HTTP {(int)response.StatusCode}.");
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("requestToken").GetString()!;
    }

    private static async Task<JsonDocument> StartAsync(HttpClient browser, string csrf)
    {
        using var response = await PostAsync(browser, Mfa + "/start", csrf, new { });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task AssertStatusAsync(HttpClient client, string route, HttpStatusCode status)
    {
        using var response = await client.GetAsync(Path(route));
        Assert.Equal(status, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient client, string route, string csrf, object body, string origin = Origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Path(route)) { Content = JsonContent.Create(body) };
        request.Headers.Add("Origin", origin);
        request.Headers.Add("X-Bootstrap-CSRF", csrf);
        return await client.SendAsync(request);
    }

    private static Uri Path(string route) => new(route, UriKind.Relative);
}
