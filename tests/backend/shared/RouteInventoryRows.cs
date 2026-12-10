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
internal static class RouteInventoryRows
{
    internal const string Header = "# kind\tmethods\tpath\tauthorization\tanonymous\tname\torder\textra";
    internal const string UpdateVariable = "UPDATE_ROUTE_INVENTORY";

    internal static bool Updating => Environment.GetEnvironmentVariable(UpdateVariable) == "1";

    internal sealed record Row(string Kind, string Methods, string Path, string Authorization, string Anonymous,
        string Name, string Order, string Extra)
    {
        public override string ToString() =>
            string.Join('\t', Kind, Methods, Path, Authorization, Anonymous, Name, Order, Extra);
    }

    internal static IReadOnlyList<Row> Describe(EndpointDataSource source, Func<RouteEndpoint, string> extra) =>
        source.Endpoints.OfType<RouteEndpoint>()
            .Select(endpoint => Describe(endpoint, extra(endpoint)))
            .OrderBy(row => row.Kind == "business" ? 0 : 1)
            .ThenBy(row => row.Path, StringComparer.Ordinal)
            .ThenBy(row => row.Methods, StringComparer.Ordinal)
            .ThenBy(row => row.ToString(), StringComparer.Ordinal)
            .ToArray();

    internal static Row Describe(RouteEndpoint endpoint, string extra)
    {
        var path = CanonicalPath(endpoint.RoutePattern);
        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods
            .Order(StringComparer.Ordinal).ToArray() ?? [];
        var name = endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName ?? "-";
        return new Row(
            IsFramework(endpoint, path) ? "framework" : "business",
            methods.Length == 0 ? "*" : string.Join(',', methods),
            path,
            Authorization(endpoint),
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
                AppendPart(builder, part);
        }

        return builder.Length == 0 ? "/" : builder.ToString();
    }

    internal static IEnumerable<string> Duplicates(IEnumerable<Row> rows) =>
        rows.SelectMany(row => row.Methods.Split(',').Select(method => method + " " + row.Path))
            .GroupBy(key => key, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key);

    internal static string Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        var removed = expected.Except(actual, StringComparer.Ordinal).ToArray();
        var added = actual.Except(expected, StringComparer.Ordinal).ToArray();
        if (removed.Length == 0 && added.Length == 0 && expected.Count == actual.Count)
            return "";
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
            builder.Append(parameter.EncodeSlashes ? "*" : "**");
        builder.Append(parameter.Name);
        foreach (var policy in parameter.ParameterPolicies)
            builder.Append(':').Append(policy.Content ?? policy.ParameterPolicy?.GetType().Name);
        if (parameter.IsOptional)
            builder.Append('?');
        if (parameter.Default is not null)
            builder.Append('=').Append(parameter.Default);
        builder.Append('}');
    }

    private static string Authorization(RouteEndpoint endpoint)
    {
        var data = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        if (data.Count == 0)
            return "-";
        var policies = data.Select(item => item.Policy ?? "(default)").Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
        var schemes = data.SelectMany(item => (item.AuthenticationSchemes ?? "").Split(',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var roles = data.SelectMany(item => (item.Roles ?? "").Split(',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var text = "policies=" + string.Join(',', policies);
        if (schemes.Length > 0)
            text += ";schemes=" + string.Join(',', schemes);
        if (roles.Length > 0)
            text += ";roles=" + string.Join(',', roles);
        return text;
    }

    private static bool IsFramework(RouteEndpoint endpoint, string path) =>
        path.StartsWith("/health", StringComparison.Ordinal)
        || path.StartsWith("/openapi", StringComparison.Ordinal)
        || path.StartsWith("/scalar", StringComparison.Ordinal)
        || path.StartsWith("/swagger", StringComparison.Ordinal)
        || endpoint.Metadata.Any(item => item.GetType().FullName == "Microsoft.AspNetCore.SignalR.HubMetadata");
}
