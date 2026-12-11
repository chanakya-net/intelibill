using ErrorOr;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.AdminIdentities;

/// <summary>
/// Refresh credential rotation (anonymous). Origin and CSRF are checked before the credential is read, so a refused
/// request never consumes it. Any refusal clears both session cookies; the browser must sign in again.
/// </summary>
[Route("api/admin/auth/refresh")]
[AllowAnonymous]
public sealed class AdminRefreshController(AdminSignInHttp http, AdminAccessTokens tokens, IMessageBus bus) : ControllerBase
{
    [HttpPost]
    public async Task<IResult> RefreshAsync()
    {
        var origin = await http.ReadOriginAsync(HttpContext);
        if (origin is null || !tokens.IsConfigured)
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SignInUnavailable);
        }

        if (!http.AcceptsMutation(HttpContext, origin))
        {
            return InvitationRequestGate.Refused(HttpContext);
        }

        var command = new RefreshAdminSessionCommand(AdminSignInHttp.ReadRefresh(HttpContext, origin));
        var result = await bus.InvokeAsync<ErrorOr<AdminSessionGrant>>(command, HttpContext.RequestAborted);
        if (result.IsError)
        {
            AdminSignInHttp.ClearSession(HttpContext, origin);
            return LicensingProblems.Problem(HttpContext, 401, result.FirstError.Code, result.FirstError.Description);
        }

        var grant = result.Value;
        AdminSignInHttp.WriteSession(HttpContext, origin, tokens.Create(grant.Session, grant.AccessIssuedAt), grant);
        return Results.Ok(new { accessExpiresAt = grant.AccessIssuedAt + AdminSession.AccessLifetime });
    }
}
