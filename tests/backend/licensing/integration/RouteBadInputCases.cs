using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using Intelibill.Tests.Integration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Builds the bad-input requests for every business route from the running endpoint table: no credentials,
/// a malformed route value, a bad typed query value, and for routes that take a body an empty body, malformed
/// JSON and a wrong media type. Used only when recording; the recorded files then drive the replay, so the
/// cases survive a route moving to another handler type.
/// </summary>
internal static class RouteBadInputCases
{
    internal const string Anonymous = "anonymous";
    internal const string ProviderOwner = "provider-owner";
    internal const string MerchantDelegation = "merchant-delegation";
    internal const string WellFormed = "authenticated-well-formed";

    private static readonly HashSet<Type> TypedQueryTypes =
    [
        typeof(Guid), typeof(int), typeof(long), typeof(bool), typeof(decimal), typeof(DateTimeOffset),
        typeof(DateTime), typeof(DateOnly), typeof(TimeSpan),
    ];

    private static readonly string[] BodyMethods = ["POST", "PUT", "PATCH", "DELETE"];

    internal static async Task<List<(string Group, JsonObject Case)>> BuildAsync(EndpointDataSource source,
        IAuthorizationPolicyProvider policies)
    {
        var cases = new List<(string, JsonObject)>();
        foreach (var endpoint in source.Endpoints.OfType<RouteEndpoint>())
        {
            var row = await RouteInventoryRows.DescribeAsync(endpoint, policies, "-");
            if (row.Kind != "business")
                continue;
            foreach (var method in row.Methods.Split(','))
                cases.AddRange(Build(endpoint, row, method).Select(item => (Group(endpoint), item)));
        }

        return cases;
    }

    internal static string Caller(RouteInventoryRows.Row row)
    {
        if (row.Anonymous != "-" || row.Authorization == "-")
            return Anonymous;
        if (LicensingRouteInventoryTests.IsDelegated(row))
            return MerchantDelegation;
        // Pending MFA enrollment has no reusable caller here, so those routes are exercised without one.
        return row.Authorization.Contains("ProviderSession", StringComparison.Ordinal) ? ProviderOwner : Anonymous;
    }

    private static IEnumerable<JsonObject> Build(RouteEndpoint endpoint, RouteInventoryRows.Row row, string method)
    {
        var route = method + " " + row.Path;
        var caller = Caller(row);
        var hasBody = BodyMethods.Contains(method);
        var path = ConcretePath(endpoint.RoutePattern, malformed: false);
        yield return Case(route, Anonymous, Anonymous, method, path,
            hasBody && caller == Anonymous ? ("application/json", "{}") : null);
        if (caller != Anonymous)
            yield return Case(route, WellFormed, caller, method, path, BodyFor(hasBody));

        var malformedPath = ConcretePath(endpoint.RoutePattern, malformed: true);
        if (malformedPath != path)
            yield return Case(route, "malformed-route-value", caller, method, malformedPath, BodyFor(hasBody));
        foreach (var name in TypedQueryParameters(endpoint))
            yield return Case(route, "bad-query-" + name, caller, method, path + "?" + name + "=abc", BodyFor(hasBody));
        if (!hasBody)
            yield break;
        yield return Case(route, "empty-body", caller, method, path, ("application/json", ""));
        yield return Case(route, "malformed-json", caller, method, path, ("application/json", "{\"broken\":"));
        yield return Case(route, "wrong-media-type", caller, method, path, ("text/plain", "{}"));
    }

    private static (string, string)? BodyFor(bool hasBody) => hasBody ? ("application/json", "{}") : null;

    private static JsonObject Case(string route, string name, string caller, string method, string path,
        (string ContentType, string Body)? body) => new()
    {
        ["route"] = route,
        ["case"] = name,
        ["caller"] = caller,
        ["request"] = new JsonObject
        {
            ["method"] = method,
            ["path"] = path,
            ["contentType"] = body?.ContentType,
            ["body"] = body?.Body,
        },
    };

    internal static string ConcretePath(RoutePattern pattern, bool malformed)
    {
        var index = 0;
        var spoiled = false;
        var segments = pattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(part => part switch
        {
            RoutePatternLiteralPart literal => literal.Content,
            RoutePatternSeparatorPart separator => separator.Content,
            RoutePatternParameterPart parameter => Value(parameter, ++index, malformed, ref spoiled),
            _ => "",
        })));
        return "/" + string.Join('/', segments);
    }

    private static string Value(RoutePatternParameterPart parameter, int index, bool malformed, ref bool spoiled)
    {
        var constraint = parameter.ParameterPolicies.Select(policy => policy.Content).FirstOrDefault();
        var typed = constraint is "guid" or "int";
        if (malformed && typed && !spoiled)
        {
            spoiled = true;
            return "malformed";
        }

        return constraint switch
        {
            "guid" => new Guid(index, 0, 0x4000, 0x80, 0, 0, 0, 0, 0, 0, 1).ToString("D"),
            "int" => index.ToString(CultureInfo.InvariantCulture),
            _ => "fixture",
        };
    }

    private static IEnumerable<string> TypedQueryParameters(RouteEndpoint endpoint)
    {
        var routeNames = endpoint.RoutePattern.Parameters.Select(parameter => parameter.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var method = endpoint.Metadata.OfType<MethodInfo>().FirstOrDefault();
        return method?.GetParameters()
            .Where(parameter => parameter.Name is not null && !routeNames.Contains(parameter.Name))
            .Where(parameter => IsTypedQuery(parameter.ParameterType))
            .Select(parameter => parameter.Name!) ?? [];
    }

    private static bool IsTypedQuery(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying.IsEnum || TypedQueryTypes.Contains(underlying);
    }

    private static string Group(RouteEndpoint endpoint)
    {
        var type = endpoint.Metadata.OfType<MethodInfo>().FirstOrDefault()?.DeclaringType;
        while (type?.DeclaringType is not null)
            type = type.DeclaringType;
        return type?.Name ?? "Unattributed";
    }
}
