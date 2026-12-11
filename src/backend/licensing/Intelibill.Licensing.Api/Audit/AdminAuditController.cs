using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Audit;

/// <summary>
/// The provider identity audit, for administrators holding the audit capability. A refused caller is audited by
/// <see cref="AdminAuditAccessDeniedHandler"/>; filters arrive as text and are judged in the handler.
/// </summary>
[Route("api/admin")]
[Authorize(Policy = ProviderSessions.AuditPolicy)]
public sealed class AdminAuditController(IMessageBus bus) : ControllerBase
{
    [HttpGet("audit")]
    [AuditDenial(BootstrapAuditAction.AuditReadDenied)]
    public async Task<IResult> ReadAsync()
    {
        var actor = ProviderSessions.ToActor(User)!;
        var parameters = Request.Query;
        var scope = parameters.TryGetValue("scope", out var named) ? named.ToArray() : null;
        var query = new ReadAdminAuditQuery(
            actor.AdminId,
            scope,
            Filter("action"),
            Filter("fromUtc"),
            Filter("toUtc"),
            Filter("pageSize"),
            Filter("cursor"));
        var page = await bus.InvokeAsync<ErrorOr<AdminAuditPage>>(query, HttpContext.RequestAborted);
        if (!page.IsError)
        {
            return Results.Ok(page.Value);
        }

        var status = page.FirstError.Type == ErrorType.Forbidden ? 403 : 400;
        return LicensingProblems.Problem(HttpContext, status, page.FirstError.Code, page.FirstError.Description);

        string? Filter(string name) => parameters.TryGetValue(name, out var value) ? value.ToString() : null;
    }
}
