using System.Net;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class OwnerBootstrapTests
{
    [Fact]
    public async Task PrivateConsoleIngress_BootstrapsOnlyForTheConfiguredBrowserOrigin()
    {
        const string privateOrigin = "https://private-licensing.example.test";
        var runtime = await NewFixtureAsync();
        var clock = new TestClock();
        var proof = await PrepareAsync(runtime, clock);
        var settings = new Dictionary<string, string?>
        {
            ["AdminConsole:PublicOrigin"] = Origin,
            ["AdminConsole:PrivateOrigin"] = privateOrigin,
        };
        await using var api = new LicensingApiFactory(runtime, environment: "Production", clock: clock, settings: settings);
        using var browser = Client(api);
        browser.DefaultRequestHeaders.Host = new Uri(privateOrigin).Authority;
        var csrf = await ReadCsrfAsync(browser);

        using var wrongOrigin = await PostAsync(browser, BootstrapPath, csrf,
            new { proofToken = proof, password = NewPassword() }, "https://elsewhere.test");
        Assert.Equal(HttpStatusCode.Forbidden, wrongOrigin.StatusCode);

        using var wrongHost = Client(api);
        wrongHost.DefaultRequestHeaders.Host = "elsewhere.test";
        wrongHost.DefaultRequestHeaders.Add("X-Forwarded-Host", new Uri(Origin).Authority);
        using var untrusted = await wrongHost.GetAsync(new Uri(BootstrapPath + "/context", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Forbidden, untrusted.StatusCode);

        using var response = await SubmitAsync(browser, csrf, proof, NewPassword());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = ReadEnrollmentCookie(response);
        Assert.Contains("secure", cookie.Attributes, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie.Attributes, StringComparison.OrdinalIgnoreCase);
    }
}
