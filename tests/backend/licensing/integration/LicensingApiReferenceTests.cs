using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// The OpenAPI document and the Scalar reference exist in Development only. The document leaves out every route another
/// service calls with a signed request, says how each remaining operation admits a caller, and carries no configured secret.
/// Outside Development neither is mapped, so the Testing route inventory and the Production host are unchanged.
/// </summary>
public sealed class LicensingApiReferenceTests
{
    private const string Document = "/openapi/v1.json";
    private const string Reference = "/scalar/v1";
    private const string Sentinel = "SENTINEL-api-reference-91b6c3";

    [Fact]
    public async Task Development_serves_a_document_without_signed_service_routes_or_secrets()
    {
        await using var api = Host("Development");
        using var client = api.CreateClient();

        using var document = await client.GetAsync(new Uri(Document, UriKind.Relative));
        using var reference = await client.GetAsync(new Uri(Reference, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, document.StatusCode);
        Assert.Equal(HttpStatusCode.OK, reference.StatusCode);
        var text = await document.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Sentinel, text, StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, await reference.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var paths = JsonElement.Parse(text).GetProperty("paths");
        var names = paths.EnumerateObject().Select(path => path.Name).ToArray();
        Assert.Contains("/api/admin/accounts/{account}/status", names);
        Assert.DoesNotContain(names, name => name.StartsWith("/internal/", StringComparison.Ordinal));
        Assert.DoesNotContain(names, name => name.StartsWith("/api/payments/webhooks/", StringComparison.Ordinal));
        Assert.Equal(
            "Requires authorization: ProviderSubscriptionStatus.",
            paths.GetProperty("/api/admin/accounts/{account}/status").GetProperty("get").GetProperty("description").GetString());
        Assert.Equal(
            "Admits a caller without a session; the action enforces its own request gates.",
            paths.GetProperty("/api/admin/auth/bootstrap/context").GetProperty("get").GetProperty("description").GetString());
    }

    [Theory]
    [InlineData("Testing")]
    [InlineData("Production")]
    public async Task Outside_development_neither_the_document_nor_the_reference_is_mapped(string environment)
    {
        await using var api = Host(environment);
        using var client = api.CreateClient();

        var patterns = api.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText ?? string.Empty)
            .ToArray();
        using var document = await client.GetAsync(new Uri(Document, UriKind.Relative));
        using var reference = await client.GetAsync(new Uri(Reference, UriKind.Relative));

        Assert.NotEmpty(patterns);
        Assert.DoesNotContain(patterns, pattern => pattern.Contains("openapi", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(patterns, pattern => pattern.Contains("scalar", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(HttpStatusCode.NotFound, document.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, reference.StatusCode);
    }

    /// <summary>A host that reaches no database, configured with secrets the document must not repeat.</summary>
    private static LicensingApiFactory Host(string environment)
    {
        var runtime = DispatchHosts.Unreachable();
        runtime.Password = Sentinel + "-password";
        return new(runtime, environment: environment, settings: new Dictionary<string, string?>
        {
            ["Payments:Simulator:WebhookSecret"] = Sentinel + "-webhook-secret",
        });
    }
}
