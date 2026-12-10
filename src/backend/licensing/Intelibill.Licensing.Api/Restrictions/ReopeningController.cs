using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Restrictions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Restrictions;

/// <summary>
/// Reviewed reopening of a closed shop by a Licensing Manager. Previews and reviews need the admin origin, CSRF proof
/// and strict bounded JSON; a pinned console session header must match the cookie's session. Authority and recent MFA
/// are re-checked in the handler.
/// </summary>
[Route("api/admin/accounts/{account:guid}/closures/{closure:guid}/shops/{shop:guid}/reopening")]
[Authorize(Policy = ProviderSessions.DevicePolicy)]
public sealed class ReopeningController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{
    private const int MaxRequestBytes = 16 * 1024;

    [HttpPost("preview")]
    public async Task<IResult> PreviewAsync([FromRoute] Guid account, [FromRoute] Guid closure, [FromRoute] Guid shop)
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await CatalogueDraftEndpoints.ReadAsync<PreviewRequest>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null) return body.Refusal;
        if (!MatchesSession(HttpContext, body.Caller!))
            return LicensingProblems.Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var command = new PreviewReopeningCommand(body.Caller!, account, closure, shop);
        var result = await bus.InvokeAsync<ErrorOr<ReopeningImpact>>(command, HttpContext.RequestAborted);
        if (result.IsError) return LicensingProblems.Problem(HttpContext, result.FirstError);
        Response.Headers.CacheControl = "no-store";
        return Results.Json(result.Value);
    }

    [HttpPost]
    public async Task<IResult> ReviewAsync([FromRoute] Guid account, [FromRoute] Guid closure, [FromRoute] Guid shop)
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await CatalogueDraftEndpoints.ReadAsync<ReviewReopeningCommand>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null) return body.Refusal;
        if (!MatchesSession(HttpContext, body.Caller!))
            return LicensingProblems.Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var command = new ConfirmReopeningCommand(body.Caller!, account, closure, shop, body.Value);
        // The review completes even if the client disconnects, so a confirmed change is never half-applied: it ignores
        // the request token.
        var result = await bus.InvokeAsync<ErrorOr<ReopeningOutcome>>(command, CancellationToken.None);
        if (result.IsError) return LicensingProblems.Problem(HttpContext, result.FirstError);
        Response.Headers.CacheControl = "no-store";
        return Results.Json(result.Value.Decision, statusCode: result.Value.Created ? 201 : 200);
    }

    private static bool MatchesSession(HttpContext context, AdminSessionCaller caller) =>
        !context.Request.Headers.TryGetValue("X-Admin-Session", out var header) ||
        Guid.TryParse(header.ToString(), out var session) && session == caller.SessionId;

    private sealed record PreviewRequest;
}
