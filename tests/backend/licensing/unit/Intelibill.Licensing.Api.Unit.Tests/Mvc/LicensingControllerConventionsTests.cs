using System.Text.RegularExpressions;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Notifications;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Licensing.Infrastructure.Notifications;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using System.Reflection;
using Intelibill.Licensing.Api.Mvc;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Routing;

namespace Intelibill.Licensing.Api.Unit.Tests.Mvc;

/// <summary>
/// Every licensing controller keeps the shape that makes it answer like the Minimal API endpoint it replaced
/// (licensing architecture: bad input and JSON options): no <c>[ApiController]</c>; each value binds explicitly
/// from the route, query
/// or a header and of a type <see cref="MinimalApiValueParser"/> parses; a JSON body only on an action that consumes
/// <c>application/json</c> (as a Minimal API body's accepts metadata does, during endpoint selection); and an
/// <see cref="IResult"/> answer, which serializes with the Minimal API JSON options.
/// </summary>
public sealed class LicensingControllerConventionsTests
{
    /// <summary>What MVC discovers as a controller: by base class, by name or by <c>[Controller]</c>.</summary>
    private static readonly Type[] Controllers = typeof(Program).Assembly.GetTypes()
        .Where(type => type is { IsClass: true, IsAbstract: false, IsPublic: true, ContainsGenericParameters: false })
        .Where(type => typeof(ControllerBase).IsAssignableFrom(type)
            || type.Name.EndsWith("Controller", StringComparison.Ordinal)
            || type.GetCustomAttribute<ControllerAttribute>(inherit: true) is not null)
        .Where(type => type.GetCustomAttribute<NonControllerAttribute>(inherit: true) is null)
        .ToArray();

    /// <summary>Data access stays in the handler, behind the message: a controller only reads the request and dispatches.</summary>
    // Budgets may read storage at an existing request gate; admitting another dependency requires an explicit review.
    private static readonly Type[] AllowedDependencies =
    [
        typeof(IMessageBus), typeof(AdminAccessTokens), typeof(AdminSignInHttp), typeof(BillingContactVerificationPage),
        typeof(BootstrapRequestGate), typeof(IAdminSignInBudget), typeof(IAntiforgery), typeof(IBootstrapSecrets),
        typeof(IContactProofBudget), typeof(IHostEnvironment), typeof(ILoggerFactory), typeof(IShopAffiliationDeliveryVerifier),
        typeof(ITrialDeliveryVerifier), typeof(InvitationRequestGate), typeof(LicensingEntitlementTransport),
        typeof(MfaEnrollmentGate), typeof(TimeProvider),
    ];

    [Fact]
    public void Controllers_are_sealed_and_answer_bad_input_themselves()
    {
        Assert.NotEmpty(Controllers);
        Assert.Null(typeof(Program).Assembly.GetCustomAttribute<ApiControllerAttribute>());
        Assert.All(Controllers, controller =>
        {
            Assert.True(typeof(ControllerBase).IsAssignableFrom(controller), $"{controller.Name} is not a ControllerBase");
            Assert.True(controller.IsSealed, controller.Name);
            Assert.Null(controller.GetCustomAttribute<ApiControllerAttribute>(inherit: true));
        });
    }

    [Fact]
    public void Controllers_bind_no_properties_and_take_no_data_access()
    {
        Assert.All(Controllers, controller =>
        {
            var bound = controller.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(property => property.GetCustomAttributes().OfType<IBindingSourceMetadata>().Any()
                    || property.GetCustomAttribute<BindPropertyAttribute>() is not null);
            Assert.Empty(bound);
            Assert.Null(controller.GetCustomAttribute<BindPropertiesAttribute>());
            var dependencies = controller.GetConstructors().SelectMany(constructor => constructor.GetParameters())
                .Select(parameter => parameter.ParameterType);
            Assert.All(dependencies, dependency => Assert.Contains(dependency, AllowedDependencies));
        });
    }

    [Fact]
    public void Route_values_are_named_in_the_route_template()
    {
        var problems = Actions().SelectMany(action => action.GetParameters()
                .Where(parameter => parameter.GetCustomAttribute<FromRouteAttribute>() is not null)
                .Where(parameter => !Regex.IsMatch(Template(action), @"\{\*{0,2}" + Regex.Escape(
                    parameter.GetCustomAttribute<FromRouteAttribute>()!.Name ?? parameter.Name!) + @"(?=[:?}=])"))
                .Select(parameter => $"{action.DeclaringType!.Name}.{action.Name}({parameter.Name})"))
            .ToArray();

        Assert.True(problems.Length == 0, "Route values missing from the template:\n" + string.Join('\n', problems));
    }

    [Fact]
    public void Actions_bind_only_explicit_values_and_json_bodies()
    {
        var problems = Actions().SelectMany(action => action.GetParameters()
                .Where(parameter => !IsAllowed(action, parameter))
                .Select(parameter => $"{action.DeclaringType!.Name}.{action.Name}({parameter.Name})"))
            .ToArray();

        Assert.True(problems.Length == 0, "Parameters bound outside the Minimal API rules:\n" + string.Join('\n', problems));
    }

    [Fact]
    public void Actions_answer_with_results()
    {
        Assert.All(Actions(), action => Assert.True(
            action.ReturnType == typeof(IResult) || action.ReturnType == typeof(Task<IResult>),
            $"{action.DeclaringType!.Name}.{action.Name} returns {action.ReturnType.Name}"));
    }

    private static IEnumerable<MethodInfo> Actions() => Controllers.SelectMany(controller =>
        controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName && method.GetCustomAttribute<NonActionAttribute>() is null));

    /// <summary>The controller's and the action's templates together, as MVC combines them.</summary>
    private static string Template(MethodInfo action) =>
        action.DeclaringType!.GetCustomAttribute<RouteAttribute>()?.Template + "/"
        + string.Concat(action.GetCustomAttributes().OfType<IRouteTemplateProvider>().Select(route => route.Template));

    private static bool IsAllowed(MethodInfo action, ParameterInfo parameter)
    {
        var source = parameter.GetCustomAttributes().OfType<IBindingSourceMetadata>().SingleOrDefault()?.BindingSource;
        if (source == BindingSource.Path || source == BindingSource.Query || source == BindingSource.Header)
        {
            return MinimalApiValueParser.Supports(parameter.ParameterType);
        }

        return source == BindingSource.Body
            && action.GetCustomAttribute<ConsumesAttribute>()?.ContentTypes.SequenceEqual(["application/json"]) == true;
    }
}
