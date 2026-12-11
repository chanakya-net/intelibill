using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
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
    public async Task<IResult> PreviewAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid closure,
        [FromRoute] Guid shop)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        var body = await ProviderConsoleWrites.ReadAsync<PreviewRequest>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        if (!ProviderConsoleRequests.MatchesSession(HttpContext, body.Caller!))
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var command = new PreviewReopeningCommand(body.Caller!, account, closure, shop);
        var result = await bus.InvokeAsync<ErrorOr<ReopeningImpact>>(command, HttpContext.RequestAborted);
        if (result.IsError)
        {
            return LicensingProblems.Problem(HttpContext, result.FirstError);
        }

        Response.Headers.CacheControl = "no-store";
        return Results.Json(result.Value);
    }

    [HttpPost]
    public async Task<IResult> ReviewAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid closure,
        [FromRoute] Guid shop)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        var body = await ProviderConsoleWrites.ReadAsync<ReviewReopeningCommand>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        if (!ProviderConsoleRequests.MatchesSession(HttpContext, body.Caller!))
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var command = new ConfirmReopeningCommand(body.Caller!, account, closure, shop, body.Value);
        // The review completes even if the client disconnects, so a confirmed change is never half-applied: it ignores
        // the request token.
        var result = await bus.InvokeAsync<ErrorOr<ReopeningOutcome>>(command, CancellationToken.None);
        if (result.IsError)
        {
            return LicensingProblems.Problem(HttpContext, result.FirstError);
        }

        Response.Headers.CacheControl = "no-store";
        return Results.Json(result.Value.Decision, statusCode: result.Value.Created ? 201 : 200);
    }

    private sealed record PreviewRequest;
}
