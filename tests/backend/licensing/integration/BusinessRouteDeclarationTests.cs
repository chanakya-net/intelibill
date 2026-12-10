using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Every licensing business route is an MVC controller action that dispatches through Wolverine. Outside the
/// controllers the host maps only its health probes and its SignalR hubs, so a route added as a Minimal API endpoint
/// fails here.
/// </summary>
public sealed class BusinessRouteDeclarationTests
{
    private static readonly string[] HealthProbes = ["/health/live", "/health/ready"];

    [Fact]
    public async Task Only_health_probes_and_hubs_are_mapped_outside_controllers()
    {
        await using var api = DispatchHosts.Licensing();

        var endpoints = api.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .ToArray();

        Assert.Contains(endpoints, endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is not null);
        Assert.Empty(endpoints
            .Where(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is null
                && !IsHub(endpoint)
                && !HealthProbes.Contains(endpoint.RoutePattern.RawText, StringComparer.Ordinal))
            .Select(endpoint => endpoint.DisplayName ?? endpoint.RoutePattern.RawText));
    }

    private static bool IsHub(RouteEndpoint endpoint) =>
        endpoint.Metadata.Any(item => item.GetType().FullName == "Microsoft.AspNetCore.SignalR.HubMetadata");
}
