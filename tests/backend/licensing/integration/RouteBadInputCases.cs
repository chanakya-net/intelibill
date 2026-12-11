using System.Globalization;
using System.Text.Json.Nodes;
using Intelibill.Tests.Integration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Builds the bad-input requests for every business route from the running endpoint table: no credentials,
/// a well-formed call by the route's caller, a malformed route value, bad and repeated typed query values, and for
/// routes that take a body an empty body, malformed JSON, a wrong or missing media type and JSON that only some
/// serializer settings accept. Provider routes are also called by an operator who holds every capability, so the
/// body is judged after the authority check. Built during replay to require coverage as well as when recording new cases.
/// </summary>
internal static class RouteBadInputCases
{
    internal const string Anonymous = "anonymous";
    internal const string ProviderOwner = "provider-owner";
    internal const string ProviderOperator = "provider-operator";
    internal const string MerchantDelegation = "merchant-delegation";
    internal const string WellFormed = "authenticated-well-formed";
    internal const string OperatorPrefix = "operator-";

    internal static readonly string[] BodyCases = ["empty-body", "malformed-json", "wrong-media-type", "missing-media-type"];

    private const string ProviderScheme = "ProviderSession";
    private static readonly string[] BodyMethods = ["POST", "PUT", "PATCH", "DELETE"];

    private static readonly HashSet<Type> TypedQueryTypes =
    [
        typeof(Guid), typeof(int), typeof(long), typeof(bool), typeof(decimal), typeof(DateTimeOffset),
        typeof(DateTime), typeof(DateOnly), typeof(TimeSpan),
    ];

    internal static async Task<List<(string Group, JsonObject Case)>> BuildAsync(EndpointDataSource source,
        IAuthorizationPolicyProvider policies)
    {
        var cases = new List<(string, JsonObject)>();
        foreach (var endpoint in source.Endpoints.OfType<RouteEndpoint>())
        {
            var row = await RouteInventoryRows.DescribeAsync(endpoint, policies, "-");
            if (row.Kind != "business")
            {
                continue;
            }

            foreach (var method in row.Methods.Split(','))
            {
                cases.AddRange(Build(endpoint, row, method).Select(item => (Group(endpoint), item)));
            }
        }

        return cases;
    }

    internal static string Caller(RouteInventoryRows.Row row)
    {
        if (row.Anonymous != "-" || row.Authorization == "-")
        {
            return Anonymous;
        }

        if (LicensingRouteInventoryTests.IsDelegated(row))
        {
            return MerchantDelegation;
        }
        // Pending MFA enrollment has no reusable caller here, so those routes are exercised without one.
        return row.Authorization.Contains(ProviderScheme, StringComparison.Ordinal) ? ProviderOwner : Anonymous;
    }

    /// <summary>The case names every route must keep, derived from its inventory row alone.</summary>
    internal static IEnumerable<string> RequiredCases(string method, string path, string caller)
    {
        yield return Anonymous;
        if (caller == Anonymous)
        {
            yield break;
        }

        yield return WellFormed;
        if (path.Contains(":guid", StringComparison.Ordinal) || path.Contains(":int", StringComparison.Ordinal))
        {
            yield return "malformed-route-value";
        }

        if (!BodyMethods.Contains(method))
        {
            yield break;
        }

        var judged = BodyCases.Concat(RequestBodyShapes.GenericCases.Select(item => item.Name));
        if (caller != ProviderOwner)
        {
            foreach (var name in judged)
            {
                yield return name;
            }

            yield break;
        }

        foreach (var name in BodyCases.Take(3))
        {
            yield return name;
        }

        foreach (var name in judged.Prepend(WellFormed))
        {
            yield return OperatorPrefix + name;
        }
    }

    private static IEnumerable<JsonObject> Build(RouteEndpoint endpoint, RouteInventoryRows.Row row, string method)
    {
        var route = method + " " + row.Path;
        var caller = Caller(row);
        var hasBody = BodyMethods.Contains(method);
        var path = ConcretePath(endpoint.RoutePattern, malformed: false);
        yield return Case(route, Anonymous, Anonymous, method, path,
            hasBody && caller == Anonymous ? ("application/json", "{}") : null);
        if (caller == Anonymous)
        {
            yield break;
        }

        yield return Case(route, WellFormed, caller, method, path, BodyFor(hasBody));
        if (method == "GET")
        {
            yield return Accepting(Case(route, "accept-xml", caller, method, path, null), "application/xml");
        }

        var malformedPath = ConcretePath(endpoint.RoutePattern, malformed: true);
        if (malformedPath != path)
        {
            yield return Case(route, "malformed-route-value", caller, method, malformedPath, BodyFor(hasBody));
        }

        foreach (var (name, type) in TypedQueryParameters(endpoint))
        {
            yield return Case(route, "bad-query-" + name, caller, method, path + "?" + name + "=abc", BodyFor(hasBody));
            var valid = ValidQueryValue(type);
            yield return Case(route, "repeated-query-" + name, caller, method,
                $"{path}?{name}={valid}&{name}={valid}", BodyFor(hasBody));
        }

        if (!hasBody)
        {
            yield break;
        }

        foreach (var item in BodyVariants(endpoint, route, caller, method, path))
        {
            yield return item;
        }
    }

    private static IEnumerable<JsonObject> BodyVariants(RouteEndpoint endpoint, string route, string caller, string method,
        string path)
    {
        var shapes = RequestBodyShapes.For(endpoint).ToArray();
        // The owner holds no business capability, so its answers stop at the authority check; the operator's do not.
        var callers = caller == ProviderOwner ? new[] { (ProviderOwner, ""), (ProviderOperator, OperatorPrefix) }
            : new[] { (caller, "") };
        foreach (var (who, prefix) in callers)
        {
            if (who == ProviderOperator)
            {
                yield return Case(route, prefix + WellFormed, who, method, path, BodyFor(true));
            }

            yield return Case(route, prefix + "empty-body", who, method, path, ("application/json", ""));
            yield return Case(route, prefix + "malformed-json", who, method, path, ("application/json", "{\"broken\":"));
            yield return Case(route, prefix + "wrong-media-type", who, method, path, ("text/plain", "{}"));
            if (who == ProviderOwner)
            {
                continue;
            }

            yield return Case(route, prefix + "missing-media-type", who, method, path, (null, "{}"));
            foreach (var (name, body) in RequestBodyShapes.GenericCases.Concat(shapes))
            {
                yield return Case(route, prefix + name, who, method, path, ("application/json", body));
            }
        }
    }

    private static (string?, string)? BodyFor(bool hasBody) => hasBody ? ("application/json", "{}") : null;

    private static JsonObject Accepting(JsonObject item, string accept)
    {
        item["request"]!["accept"] = accept;
        return item;
    }

    private static JsonObject Case(string route, string name, string caller, string method, string path,
        (string? ContentType, string Body)? body) => new()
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

    private static IEnumerable<(string Name, Type Type)> TypedQueryParameters(RouteEndpoint endpoint)
    {
        var routeNames = endpoint.RoutePattern.Parameters.Select(parameter => parameter.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var method = EndpointMethods.Get(endpoint);
        return method?.GetParameters()
            .Where(parameter => parameter.Name is not null && !routeNames.Contains(parameter.Name))
            .Where(parameter => IsTypedQuery(parameter.ParameterType))
            .Select(parameter => (parameter.Name!, Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType))
            ?? [];
    }

    private static bool IsTypedQuery(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying.IsEnum || TypedQueryTypes.Contains(underlying);
    }

    private static string ValidQueryValue(Type type) => type switch
    {
        _ when type == typeof(Guid) => "00000000-0000-4000-8000-000000000001",
        _ when type == typeof(bool) => "true",
        _ when type == typeof(DateTimeOffset) || type == typeof(DateTime) => "2026-11-14T12:00:00Z",
        _ when type == typeof(DateOnly) => "2026-11-14",
        _ when type == typeof(TimeSpan) => "00:01:00",
        _ when type.IsEnum => Enum.GetNames(type)[0],
        _ => "1",
    };

    private static string Group(RouteEndpoint endpoint)
    {
        var type = EndpointMethods.Get(endpoint)?.DeclaringType;
        while (type?.DeclaringType is not null)
        {
            type = type.DeclaringType;
        }

        return type?.Name ?? "Unattributed";
    }
}
