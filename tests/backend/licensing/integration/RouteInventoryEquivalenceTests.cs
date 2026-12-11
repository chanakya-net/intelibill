using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Intelibill.Tests.Integration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Proves the inventory renderer is blind to how a route is declared: the same routes, once as Minimal API
/// mappings and once as attribute-routed MVC actions, must render identical rows. Covers group and controller
/// policies, a policy object against the named policy it equals, anonymous access, constraints, defaults, names
/// and verbs.
/// </summary>
public sealed class RouteInventoryEquivalenceTests
{
    private const string Policy = "EquivalenceCapability";
    private const string Scheme = "EquivalenceScheme";

    [Fact]
    public async Task Minimal_api_and_mvc_declarations_of_the_same_routes_render_the_same_rows()
    {
        var minimal = await RowsAsync(MapMinimal);
        var mvc = await RowsAsync(app => app.MapControllers());

        Assert.Equal(6, minimal.Count);
        Assert.Equal(minimal.Select(row => row.ToString()), mvc.Select(row => row.ToString()));
    }

    [Fact]
    public async Task A_changed_scheme_or_requirement_changes_the_row()
    {
        var expected = await RowsAsync(MapMinimal);
        var weaker = await RowsAsync(app =>
        {
            MapMinimal(app);
            app.MapGet("/equivalence/weaker", () => Results.Ok()).RequireAuthorization(
                new AuthorizationPolicyBuilder(Scheme).RequireAuthenticatedUser().Build());
            app.MapGet("/equivalence/other-scheme", () => Results.Ok()).RequireAuthorization(
                new AuthorizationPolicyBuilder("OtherScheme").RequireAuthenticatedUser().RequireClaim("capability", "x").Build());
        });

        var named = expected.Single(row => row.Path == "/equivalence/accounts/{account:guid}/items").Authorization;
        Assert.NotEqual(named, weaker.Single(row => row.Path == "/equivalence/weaker").Authorization);
        Assert.NotEqual(named, weaker.Single(row => row.Path == "/equivalence/other-scheme").Authorization);
    }

#pragma warning disable ASP0018 // Keep the route template under test, including unused placeholders.
    private static void MapMinimal(WebApplication app)
    {
        var accounts = app.MapGroup("/equivalence/accounts").RequireAuthorization(Policy);
        accounts.MapPost("/{account:guid}/items", () => Results.Ok());
        accounts.MapGet("/{account:guid}/items/{page:int=1}", () => Results.Ok()).AllowAnonymous();
        accounts.MapDelete("/{account:guid}/items/{item?}", () => Results.Ok());
        app.MapPost("/equivalence/objects/{id:guid}", () => Results.Ok()).RequireAuthorization(CapabilityPolicy());
        app.MapGet("/equivalence/named", () => Results.Ok()).RequireAuthorization(Policy).WithName("equivalence-named");
        app.MapPut("/equivalence/open/{**rest}", () => Results.Ok()).AllowAnonymous();
#pragma warning restore ASP0018
    }

    private static AuthorizationPolicy CapabilityPolicy() =>
        new AuthorizationPolicyBuilder(Scheme).RequireAuthenticatedUser().RequireClaim("capability", "manage").Build();

    private static async Task<IReadOnlyList<RouteInventoryRows.Row>> RowsAsync(Action<WebApplication> map)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Services.AddAuthorizationBuilder().AddPolicy(Policy, CapabilityPolicy());
        builder.Services.AddControllers().ConfigureApplicationPartManager(parts =>
        {
            parts.ApplicationParts.Clear();
            parts.ApplicationParts.Add(new AssemblyPart(typeof(RouteInventoryEquivalenceTests).Assembly));
            parts.FeatureProviders.Add(new OnlyEquivalenceControllers());
        });
        await using var app = builder.Build();
        map(app);
        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).ToArray();
        return await RouteInventoryRows.DescribeAsync(endpoints,
            app.Services.GetRequiredService<IAuthorizationPolicyProvider>(), _ => "-");
    }

    // Only these two classes, never any other controller-shaped type a test assembly may hold.
    private sealed class OnlyEquivalenceControllers : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            feature.Controllers.Clear();
            feature.Controllers.Add(typeof(EquivalenceAccountsActions).GetTypeInfo());
            feature.Controllers.Add(typeof(EquivalenceOtherActions).GetTypeInfo());
        }
    }
}

// Not named *Controller and not marked [Controller], so no host discovers them unless asked by name.
[SuppressMessage("Performance", "CA1822", Justification = "MVC actions must be instance methods.")]
[Route("equivalence/accounts")]
[Authorize(Policy = "EquivalenceCapability")]
public sealed class EquivalenceAccountsActions
{
    [HttpPost("{account:guid}/items")]
    public IResult Create() => Results.Ok();

    [HttpGet("{account:guid}/items/{page:int=1}")]
    [AllowAnonymous]
    public IResult Page() => Results.Ok();

    [HttpDelete("{account:guid}/items/{item?}")]
    public IResult Remove() => Results.Ok();
}

[SuppressMessage("Performance", "CA1822", Justification = "MVC actions must be instance methods.")]
[Route("equivalence")]
public sealed class EquivalenceOtherActions
{
    [HttpPost("objects/{id:guid}")]
    [Authorize(Policy = "EquivalenceCapability")]
    public IResult ById() => Results.Ok();

    [HttpGet("named", Name = "equivalence-named")]
    [Authorize("EquivalenceCapability")]
    public IResult Named() => Results.Ok();

    [HttpPut("open/{**rest}")]
    [AllowAnonymous]
    public IResult Open() => Results.Ok();
}
