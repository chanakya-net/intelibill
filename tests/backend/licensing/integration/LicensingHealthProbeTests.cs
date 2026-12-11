using System.Net;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class LicensingHealthProbeTests
{
    [Theory]
    [InlineData("/health/live", HttpStatusCode.OK, "live")]
    [InlineData("/health/ready", HttpStatusCode.ServiceUnavailable, "unavailable")]
    public async Task Probes_are_anonymous_gets_with_exact_no_store_json(string path, HttpStatusCode status, string state)
    {
        await using var api = DispatchHosts.Licensing();
        using var client = api.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(status, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Equal($$"""{"service":"intelibill-licensing","status":"{{state}}"}""", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Probes_do_not_accept_posts(string path)
    {
        await using var api = DispatchHosts.Licensing();
        using var client = api.CreateClient();

        using var response = await client.PostAsync(new Uri(path, UriKind.Relative), null);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }
}
