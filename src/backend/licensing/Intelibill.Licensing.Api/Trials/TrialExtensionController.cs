using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Trials;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Trials;

/// <summary>
/// Provider trial extensions through a real provider session only. Writes need the admin origin, CSRF proof and strict
/// bounded JSON; a pinned console session header must match the cookie's session. The persisted Licensing Manager
/// grant and recent MFA are re-checked in the handler.
/// </summary>
[Route("api/admin/accounts/{account:guid}/shops/{shop:guid}/trial-extensions")]
[Authorize(Policy = ProviderSessions.GrantPolicy)]
public sealed class TrialExtensionController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{
    private const string SessionHeader = "X-Admin-Session";
    private const int MaxRequestBytes = 16 * 1024;

    [HttpPost("preview")]
    public async Task<IResult> PreviewAsync([FromRoute] Guid account, [FromRoute] Guid shop)
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await CatalogueDraftEndpoints.ReadAsync<TrialExtensionDraftV1>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null) return body.Refusal;
        if (!MatchesSession(HttpContext, body.Caller!)) return Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var command = new PreviewTrialExtensionCommand(body.Caller!, account, shop, body.Value);
        // Previews and extensions ignore the request token, as these routes always did: a confirmed extension completes
        // even if the client disconnects, and a preview confirms nothing.
        return Respond(HttpContext, await bus.InvokeAsync<ErrorOr<TrialExtensionPreviewV1>>(command, CancellationToken.None));
    }

    [HttpPost]
    public async Task<IResult> ExtendAsync([FromRoute] Guid account, [FromRoute] Guid shop)
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await CatalogueDraftEndpoints.ReadAsync<ConfirmTrialExtensionV1>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null) return body.Refusal;
        if (!MatchesSession(HttpContext, body.Caller!)) return Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var command = new ExtendTrialCommand(body.Caller!, account, shop, body.Value);
        var result = await bus.InvokeAsync<ErrorOr<TrialExtensionOutcome>>(command, CancellationToken.None);
        if (result.IsError) return Problem(HttpContext, result.FirstError);
        Response.Headers.CacheControl = "no-store";
        return Results.Json(result.Value.Result, statusCode: result.Value.Created ? 201 : 200);
    }

    [HttpGet("operations/{operationKey:guid}")]
    public async Task<IResult> RecoverAsync([FromRoute] Guid account, [FromRoute] Guid shop, [FromRoute] Guid operationKey)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller || !MatchesSession(HttpContext, caller))
            return Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var query = new RecoverTrialExtensionQuery(caller, account, shop, operationKey);
        return Respond(HttpContext, await bus.InvokeAsync<ErrorOr<TrialExtensionResultV1>>(query, HttpContext.RequestAborted));
    }

    // Console requests pin the session confirmed by the tab so a cookie change cannot reassign a request.
    private static bool MatchesSession(HttpContext context, AdminSessionCaller caller) =>
        !context.Request.Headers.TryGetValue(SessionHeader, out var value)
        || Guid.TryParse(value.ToString(), out var sessionId) && sessionId == caller.SessionId;

    private static IResult Respond<T>(HttpContext context, ErrorOr<T> result)
    {
        if (result.IsError) return Problem(context, result.FirstError);
        context.Response.Headers.CacheControl = "no-store";
        return Results.Json(result.Value);
    }

    private static IResult Problem(HttpContext context, Error error) => LicensingProblems.Problem(context, error);
}
