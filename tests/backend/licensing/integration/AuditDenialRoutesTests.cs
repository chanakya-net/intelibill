using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// <c>AdminAuditAccessDeniedHandler</c> writes the access-denied audit row only for an endpoint that carries
/// <c>AuditDenial</c> metadata (an internal record, matched here by name). A route that moves to a controller must keep
/// it, with the same action.
/// </summary>
public sealed class AuditDenialRoutesTests
{
    private static readonly string[] Expected =
    [
        "GET /api/admin/audit AuditDenial { Action = AuditReadDenied }",
        "GET /api/admin/users AuditDenial { Action = AdminCapabilitiesDenied }",
        "POST /api/admin/invitations AuditDenial { Action = InvitationManagementDenied }",
        "POST /api/admin/recovery/resets AuditDenial { Action = RecoveryResetDenied }",
        "PUT /api/admin/users/{adminId:guid}/capabilities AuditDenial { Action = AdminCapabilitiesDenied }",
    ];

    [Fact]
    public async Task The_routes_that_audit_denied_access_are_unchanged()
    {
        await using var api = DispatchHosts.Licensing();

        var audited = api.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => endpoint.Metadata
                .Where(metadata => metadata.GetType().Name == "AuditDenial")
                .Select(metadata => Describe(endpoint, metadata)))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(Expected, audited);
    }

    /// <summary>
    /// Method, path with a leading and no trailing slash (a Minimal API group root ends in one, a controller route
    /// starts without one), and the record's own text.
    /// </summary>
    private static string Describe(RouteEndpoint endpoint, object denial)
    {
        var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"];
        var path = "/" + endpoint.RoutePattern.RawText!.Trim('/');
        return $"{string.Join(',', methods)} {path} {denial}";
    }
}
