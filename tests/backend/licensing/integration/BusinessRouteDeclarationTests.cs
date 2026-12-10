using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Every licensing business route is an MVC controller action that dispatches through Wolverine. Outside the
/// controllers the host maps only its health probes and its three SignalR hubs (each with its negotiate endpoint), so a
/// route added as a Minimal API endpoint, or a business feature added as a new hub, fails here.
/// </summary>
public sealed class BusinessRouteDeclarationTests
{
    private static readonly string[] Hubs =
    [
        BillingChangeHintV1.Path,
        "/api/admin/live/registered-shops",
        "/api/admin/live/finance",
    ];

    private static readonly string[] OutsideControllers =
    [
        "/health/live",
        "/health/ready",
        .. Hubs,
        .. Hubs.Select(hub => hub + "/negotiate"),
    ];

    [Fact]
    public async Task Only_health_probes_and_hubs_are_mapped_outside_controllers()
    {
        await using var api = DispatchHosts.Licensing();

        var endpoints = api.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .ToArray();
        var outside = endpoints
            .Where(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is null)
            .Select(endpoint => endpoint.RoutePattern.RawText)
            .Order(StringComparer.Ordinal);

        Assert.Contains(endpoints, endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is not null);
        Assert.Equal(OutsideControllers.Order(StringComparer.Ordinal), outside);
    }
}
