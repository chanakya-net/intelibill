using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Every licensing route carries authorization metadata, or is listed in <c>licensing-route-protocols.tsv</c> with the
/// protocol that admits its caller instead. A new anonymous route, or one that forgot its policy, fails here until its
/// protocol is recorded; a listed route that gains a policy, or disappears, fails too.
/// </summary>
public sealed class LicensingRouteAuthorizationTests
{
    private const string ProtocolFile = "tests/backend/licensing/integration/licensing-route-protocols.tsv";

    private static readonly Dictionary<string, string> Protocols = new(StringComparer.Ordinal)
    {
        ["setup-proof"] =
            "No administrator exists yet: the one-time setup proof, the prepared origin, the CSRF proof and the setup budget "
            + "admit the first owner.",
        ["console-sign-in"] =
            "The caller has no session yet, or presents only its refresh cookie: the credentials or the cookie are the proof, "
            + "behind the origin, CSRF and sign-in budget gates.",
        ["invitation-token"] =
            "The invitee has no identity yet: the emailed invitation token is the proof, behind the origin, CSRF and budget gates.",
        ["recovery-code"] =
            "The administrator has lost the authenticator: a recovery code, a reviewed reset token or a continuation key is "
            + "the proof, behind the sign-in budget.",
        ["gateway-signature"] =
            "The payment gateway signs the raw body, and the controller verifies the signature before anything else.",
        ["billing-contact-proof"] =
            "The billing contact proves the address with the emailed one-time proof, behind the proof budget and origin check.",
        ["merchant-signed"] =
            "The merchant API signs a service assertion for the exact path (and body digest); the controller or hub verifies "
            + "it before it decodes or admits anything.",
        ["health-probe"] = "The platform probes liveness and readiness; the answer reveals no business data.",
    };

    [Fact]
    public async Task Every_route_without_authorization_metadata_is_listed_with_its_protocol()
    {
        await using var api = DispatchHosts.Licensing();

        var routes = api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToArray();
        var unprotected = routes
            .Where(endpoint => !DeclaresAuthorization(endpoint))
            .Select(Key)
            .Order(StringComparer.Ordinal);

        Assert.Contains(routes, DeclaresAuthorization);
        Assert.Equal(Listed().Select(row => row.Route).Order(StringComparer.Ordinal), unprotected);
    }

    [Fact]
    public void Every_listed_route_names_a_protocol_with_its_reason()
    {
        var rows = Listed();

        Assert.NotEmpty(rows);
        Assert.Equal(rows.Length, rows.Select(row => row.Route).Distinct(StringComparer.Ordinal).Count());
        Assert.All(rows, row => Assert.Contains(row.Protocol, Protocols.Keys));
        Assert.All(Protocols, protocol => Assert.Contains(rows, row => row.Protocol == protocol.Key));
    }

    private static bool DeclaresAuthorization(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
        && (endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Count > 0
            || endpoint.Metadata.GetMetadata<AuthorizationPolicy>() is not null);

    private static string Key(RouteEndpoint endpoint)
    {
        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { Count: > 0 } verbs
            ? string.Join(',', verbs.Order(StringComparer.Ordinal))
            : "*";
        return $"{methods} /{endpoint.RoutePattern.RawText!.TrimStart('/')}";
    }

    private static (string Route, string Protocol)[] Listed() =>
    [
        .. File.ReadAllLines(Path.Combine(ProjectPaths.Root, ProtocolFile))
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split('\t'))
            .Select(columns => ($"{columns[0]} {columns[1]}", columns[2])),
    ];
}
