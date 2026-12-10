using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Api.Audit;

internal static class AdminAuditEndpoints
{
    internal static void MapAdminAudit(this WebApplication app) =>
        app.MapGet("/api/admin/audit", ReadAsync).RequireAuthorization(ProviderSessions.AuditPolicy)
            .WithMetadata(new AuditDenial(BootstrapAuditAction.AuditReadDenied));

    private static async Task<IResult> ReadAsync(HttpContext context, ReadAdminAuditQueryHandler query)
    {
        var actor = ProviderSessions.ToActor(context.User)!;
        var parameters = context.Request.Query;
        var scope = parameters.TryGetValue("scope", out var named) ? named.ToArray() : null;
        var page = await query.ReadAsync(actor.AdminId, scope, Filter("action"), Filter("fromUtc"), Filter("toUtc"),
            Filter("pageSize"), Filter("cursor"), context.RequestAborted);
        if (!page.IsError)
            return Results.Ok(page.Value);
        var status = page.FirstError.Type == ErrorType.Forbidden ? 403 : 400;
        return BootstrapHttp.Problem(context, status, page.FirstError.Code, page.FirstError.Description);

        string? Filter(string name) => parameters.TryGetValue(name, out var value) ? value.ToString() : null;
    }
}
