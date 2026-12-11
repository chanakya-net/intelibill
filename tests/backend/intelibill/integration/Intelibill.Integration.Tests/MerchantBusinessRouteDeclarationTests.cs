using Intelibill.Tests.Integration;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

/// <summary>
/// Every merchant business route is an MVC controller action. Outside the controllers the host maps only its health
/// probes, its three SignalR hubs (each with its negotiate endpoint) and, in Development, the OpenAPI document and the
/// Scalar reference, so a business route added as a Minimal API endpoint fails here.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class MerchantBusinessRouteDeclarationTests(PostgreSqlTestFixture fixture)
{
    private static readonly string[] Hubs = ["/hubs/billing-updates", "/hubs/products", "/hubs/shop-updates"];

    private static readonly string[] Development =
    [
        "/openapi/{documentName}.json",
        "/scalar/favicon.svg",
        "/scalar/scalar.aspnetcore.js",
        "/scalar/scalar.js",
        "/scalar/{documentName?}",
    ];

    private static readonly string[] OutsideControllers =
    [
        "/health/live",
        "/health/ready",
        .. Hubs,
        .. Hubs.Select(hub => hub + "/negotiate"),
        .. Development,
    ];

    [Fact]
    public async Task Only_health_probes_hubs_and_development_references_are_mapped_outside_controllers()
    {
        using var factory = new ApiWebApplicationFactory(fixture);
        await factory.InitializeAsync();

        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .ToArray();
        var outside = endpoints
            .Where(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is null)
            .Select(endpoint => RouteInventoryRows.CanonicalPath(endpoint.RoutePattern))
            .Order(StringComparer.Ordinal);

        Assert.Contains(endpoints, endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is not null);
        Assert.Equal(OutsideControllers.Order(StringComparer.Ordinal), outside);
    }
}
