using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Options;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class EndpointMethodDiscoveryTests
{
    [Fact]
    public async Task Mvc_action_descriptors_supply_typed_query_cases_without_raw_method_metadata()
    {
        var endpoint = Endpoint(nameof(Query), "GET");
        Assert.Null(endpoint.Metadata.GetMetadata<System.Reflection.MethodInfo>());

        var cases = await BuildAsync(endpoint);

        Assert.Contains(cases, item => item.Case["case"]!.GetValue<string>() == "bad-query-limit");
        Assert.Contains(cases, item => item.Case["case"]!.GetValue<string>() == "repeated-query-limit");
        Assert.DoesNotContain(cases, item => item.Group == "Unattributed");
    }

    [Fact]
    public async Task Mvc_action_body_reads_supply_known_property_and_quoted_number_cases()
    {
        var endpoint = Endpoint(nameof(BodyAsync), "POST");

        var cases = await BuildAsync(endpoint);

        Assert.Contains(cases, item => item.Case["case"]!.GetValue<string>() == "operator-known-property");
        Assert.Contains(cases, item => item.Case["case"]!.GetValue<string>() == "operator-quoted-number");
    }

    private static Task<List<(string Group, System.Text.Json.Nodes.JsonObject Case)>> BuildAsync(RouteEndpoint endpoint) =>
        RouteBadInputCases.BuildAsync(new DefaultEndpointDataSource(endpoint),
            new DefaultAuthorizationPolicyProvider(Options.Create(new AuthorizationOptions())));

    private static RouteEndpoint Endpoint(string method, string verb) => new(
        _ => Task.CompletedTask,
        RoutePatternFactory.Parse("/api/probe"),
        0,
        new EndpointMetadataCollection(
            new ControllerActionDescriptor { MethodInfo = typeof(EndpointMethodDiscoveryTests).GetMethod(method)! },
            new HttpMethodMetadata([verb]),
            new AuthorizeAttribute { AuthenticationSchemes = "ProviderSession" }),
        method);

    public static int Query([FromQuery] int? limit) => limit ?? 0;

    public static ValueTask<ProbeBody?> BodyAsync(HttpRequest request) => request.ReadFromJsonAsync<ProbeBody>();

    public sealed record ProbeBody(int Count);
}
