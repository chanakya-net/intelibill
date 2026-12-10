using System.Reflection;
using Intelibill.Licensing.Api.Mvc;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Intelibill.Licensing.Api.Unit.Tests.Mvc;

/// <summary>
/// Every licensing controller keeps the shape that makes it answer like the Minimal API endpoint it replaced
/// (conversion rules 5 and 6): no <c>[ApiController]</c>; every value parameter bound explicitly from the route, query
/// or a header and of a type <see cref="MinimalApiValueParser"/> parses; a JSON body only on an action that consumes
/// <c>application/json</c> (as a Minimal API body's accepts metadata does, during endpoint selection); and an
/// <see cref="IResult"/> answer, which serializes with the Minimal API JSON options.
/// </summary>
public sealed class LicensingControllerConventionsTests
{
    private static readonly Type[] Controllers = typeof(Program).Assembly.GetTypes()
        .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract)
        .ToArray();

    [Fact]
    public void Controllers_are_sealed_and_answer_bad_input_themselves()
    {
        Assert.NotEmpty(Controllers);
        Assert.All(Controllers, controller =>
        {
            Assert.True(controller.IsSealed, controller.Name);
            Assert.Null(controller.GetCustomAttribute<ApiControllerAttribute>(inherit: true));
        });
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

    private static bool IsAllowed(MethodInfo action, ParameterInfo parameter)
    {
        var source = parameter.GetCustomAttributes().OfType<IBindingSourceMetadata>().SingleOrDefault()?.BindingSource;
        if (source == BindingSource.Path || source == BindingSource.Query || source == BindingSource.Header)
            return MinimalApiValueParser.Supports(parameter.ParameterType);
        return source == BindingSource.Body
            && action.GetCustomAttribute<ConsumesAttribute>()?.ContentTypes.SequenceEqual(["application/json"]) == true;
    }
}
