using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;

namespace Intelibill.Tests.Integration;

/// <summary>
/// Renders the runtime endpoint table as stable rows that depend only on what a caller can observe: the route
/// pattern, verbs, authorization and explicit names. Handler types, display names and metadata order are left
/// out, so a Minimal API route and an equivalent MVC action render identically.
/// </summary>
internal static partial class RouteInventoryRows
{
    internal const string Header = "# kind\tmethods\tpath\tauthorization\tanonymous\tname\torder\textra";
    internal const string UpdateVariable = "UPDATE_ROUTE_INVENTORY";

    internal static bool Updating => UpdateRequested(UpdateVariable);

    /// <summary>
    /// Whether an expectation-rewrite switch is on. In CI it is refused: a run that rewrites its expectations passes
    /// whatever the code does.
    /// </summary>
    internal static bool UpdateRequested(string variable)
    {
        if (Environment.GetEnvironmentVariable(variable) != "1")
        {
            return false;
        }

        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"))
            || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")))
        {
            throw new InvalidOperationException($"{variable}=1 rewrites expectations and is refused in CI.");
        }

        return true;
    }

    internal sealed record Row(string Kind, string Methods, string Path, string Authorization, string Anonymous,
        string Name, string Order, string Extra)
    {
        public override string ToString() =>
            string.Join('\t', Kind, Methods, Path, Authorization, Anonymous, Name, Order, Extra);
    }

    internal static Task<IReadOnlyList<Row>> DescribeAsync(EndpointDataSource source, IAuthorizationPolicyProvider policies,
        Func<RouteEndpoint, string> extra) =>
        DescribeAsync(source.Endpoints, policies, extra);

    internal static async Task<IReadOnlyList<Row>> DescribeAsync(IEnumerable<Endpoint> endpoints,
        IAuthorizationPolicyProvider policies, Func<RouteEndpoint, string> extra)
    {
        var rows = new List<Row>();
        foreach (var endpoint in endpoints.OfType<RouteEndpoint>())
        {
            rows.Add(await DescribeAsync(endpoint, policies, extra(endpoint)));
        }

        return rows.OrderBy(row => row.Kind == "business" ? 0 : 1)
            .ThenBy(row => row.Path, StringComparer.Ordinal)
            .ThenBy(row => row.Methods, StringComparer.Ordinal)
            .ThenBy(row => row.ToString(), StringComparer.Ordinal)
            .ToArray();
    }

    internal static async Task<Row> DescribeAsync(RouteEndpoint endpoint, IAuthorizationPolicyProvider policies,
        string extra)
    {
        var path = CanonicalPath(endpoint.RoutePattern);
        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods
            .Order(StringComparer.Ordinal).ToArray() ?? [];
        var name = endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName ?? "-";
        return new Row(
            IsFramework(endpoint, path) ? "framework" : "business",
            methods.Length == 0 ? "*" : string.Join(',', methods),
            path,
            await AuthorizationAsync(endpoint, policies),
            endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null ? "-" : "anonymous",
            name,
            endpoint.Order == 0 ? "-" : endpoint.Order.ToString(System.Globalization.CultureInfo.InvariantCulture),
            extra);
    }

    /// <summary>The route as a caller addresses it, with a leading slash and every constraint and default.</summary>
    internal static string CanonicalPath(RoutePattern pattern)
    {
        var builder = new StringBuilder();
        foreach (var segment in pattern.PathSegments)
        {
            builder.Append('/');
            foreach (var part in segment.Parts)
            {
                AppendPart(builder, part);
            }
        }

        return builder.Length == 0 ? "/" : builder.ToString();
    }

    /// <summary>
    /// Routes the router cannot tell apart: the same verb (or any verb, <c>*</c>) on a path that differs at most in
    /// parameter names and constraints.
    /// </summary>
    internal static IEnumerable<string> Duplicates(IEnumerable<Row> rows)
    {
        var keyed = rows.SelectMany(row => row.Methods.Split(',').Select(method => (Method: method, Row: row)))
            .GroupBy(item => ParameterShape().Replace(item.Row.Path, "{}"), StringComparer.Ordinal);
        foreach (var group in keyed)
        {
            var items = group.ToArray();
            for (var first = 0; first < items.Length; first++)
            {
                for (var second = first + 1; second < items.Length; second++)
                {
                    var (a, b) = (items[first], items[second]);
                    if (Overlap(a.Method, b.Method))
                    {
                        yield return $"{a.Method} {a.Row.Path} / {b.Method} {b.Row.Path}";
                    }
                }
            }
        }
    }

    private static bool Overlap(string first, string second) => first == second || first == "*" || second == "*";

    [System.Text.RegularExpressions.GeneratedRegex(@"\{[^}]*\}")]
    private static partial System.Text.RegularExpressions.Regex ParameterShape();

    internal static string Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        var removed = expected.Except(actual, StringComparer.Ordinal).ToArray();
        var added = actual.Except(expected, StringComparer.Ordinal).ToArray();
        if (removed.Length == 0 && added.Length == 0 && expected.Count == actual.Count)
        {
            return "";
        }

        return $"Route inventory changed. Set {UpdateVariable}=1 to rewrite it after review.\n"
            + $"Removed or changed:\n{string.Join('\n', removed)}\nAdded or changed:\n{string.Join('\n', added)}";
    }

    internal static async Task<string> MatchFileAsync(string path, IReadOnlyList<Row> rows)
    {
        var actual = rows.Select(row => row.ToString()).ToArray();
        if (Updating)
        {
            await File.WriteAllLinesAsync(path, [Header, .. actual]);
            return "";
        }

        var expected = (await File.ReadAllLinesAsync(path)).Where(line => !line.StartsWith('#')).ToArray();
        return Compare(expected, actual);
    }

    private static void AppendPart(StringBuilder builder, RoutePatternPart part)
    {
        switch (part)
        {
            case RoutePatternLiteralPart literal:
                builder.Append(literal.Content);
                break;
            case RoutePatternSeparatorPart separator:
                builder.Append(separator.Content);
                break;
            case RoutePatternParameterPart parameter:
                AppendParameter(builder, parameter);
                break;
        }
    }

    private static void AppendParameter(StringBuilder builder, RoutePatternParameterPart parameter)
    {
        builder.Append('{');
        if (parameter.IsCatchAll)
        {
            builder.Append(parameter.EncodeSlashes ? "*" : "**");
        }

        builder.Append(parameter.Name);
        foreach (var policy in parameter.ParameterPolicies)
        {
            builder.Append(':').Append(policy.Content ?? policy.ParameterPolicy?.GetType().Name);
        }

        if (parameter.IsOptional)
        {
            builder.Append('?');
        }

        if (parameter.Default is not null)
        {
            builder.Append('=').Append(parameter.Default);
        }

        builder.Append('}');
    }

    /// <summary>
    /// The policy the authorization middleware evaluates, combined the way it combines it, rendered by schemes and
    /// requirements. A named policy, a policy object, a group convention and an attribute that demand the same
    /// thing render the same; a changed scheme or requirement changes the row.
    /// </summary>
    private static async Task<string> AuthorizationAsync(RouteEndpoint endpoint, IAuthorizationPolicyProvider provider)
    {
        var policy = await AuthorizationPolicy.CombineAsync(provider,
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>(),
            endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>());
        var extra = endpoint.Metadata.GetOrderedMetadata<IAuthorizationRequirementData>()
            .SelectMany(data => data.GetRequirements()).ToArray();
        if (extra.Length > 0)
        {
            var required = new AuthorizationPolicyBuilder().AddRequirements(extra).Build();
            policy = policy is null ? required : AuthorizationPolicy.Combine(policy, required);
        }

        if (policy is null)
        {
            return "-";
        }

        var schemes = policy.AuthenticationSchemes.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var requirements = policy.Requirements.Select(Describe).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
        return $"schemes={(schemes.Length == 0 ? "(default)" : string.Join(',', schemes))};"
            + $"requirements={string.Join(',', requirements)}";
    }

    private static string Describe(IAuthorizationRequirement requirement) => requirement switch
    {
        Microsoft.AspNetCore.Authorization.Infrastructure.DenyAnonymousAuthorizationRequirement => "authenticated",
        Microsoft.AspNetCore.Authorization.Infrastructure.ClaimsAuthorizationRequirement claim =>
            $"claim:{claim.ClaimType}" + (claim.AllowedValues is { } values && values.Any()
                ? "=" + string.Join('|', values.Order(StringComparer.Ordinal))
                : ""),
        Microsoft.AspNetCore.Authorization.Infrastructure.RolesAuthorizationRequirement roles =>
            "roles:" + string.Join('|', roles.AllowedRoles.Order(StringComparer.Ordinal)),
        Microsoft.AspNetCore.Authorization.Infrastructure.NameAuthorizationRequirement name => "name:" + name.RequiredName,
        _ => requirement.ToString() is { } text && text != requirement.GetType().FullName
            ? requirement.GetType().FullName + ":" + text
            : requirement.GetType().FullName!,
    };

    private static bool IsFramework(RouteEndpoint endpoint, string path) =>
        path.StartsWith("/health", StringComparison.Ordinal)
        || path.StartsWith("/openapi", StringComparison.Ordinal)
        || path.StartsWith("/scalar", StringComparison.Ordinal)
        || path.StartsWith("/swagger", StringComparison.Ordinal)
        || endpoint.Metadata.Any(item => item.GetType().FullName == "Microsoft.AspNetCore.SignalR.HubMetadata");
}
