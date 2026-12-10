using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Grants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Grants;

/// <summary>
/// Provider complimentary grants through a real provider session only (never the local fixture scheme). Writes
/// need the admin origin, CSRF proof and strict bounded JSON; a pinned console session header must match the
/// cookie's session. The persisted Licensing Manager grant and recent MFA are re-checked in the handler.
/// </summary>
[Route("api/admin/accounts/{account:guid}/grants/complimentary")]
[Authorize(Policy = ProviderSessions.GrantPolicy)]
public sealed class ComplimentaryGrantController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{
    private const string SessionHeader = "X-Admin-Session";
    private const int MaxRequestBytes = 16 * 1024;

    [HttpPost("preview")]
    public async Task<IResult> PreviewAsync([FromRoute] Guid account)
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await CatalogueDraftEndpoints.ReadAsync<ComplimentaryGrantDraftV1>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null) return body.Refusal;
        if (!MatchesSession(HttpContext, body.Caller!)) return Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var command = new PreviewComplimentaryGrantCommand(body.Caller!, account, body.Value);
        // Previews and grants ignore the request token, as these routes always did: a confirmed grant completes even if
        // the client disconnects, and a preview confirms nothing.
        return Respond(HttpContext, await bus.InvokeAsync<ErrorOr<ComplimentaryGrantPreviewV1>>(command, CancellationToken.None));
    }

    [HttpPost]
    public async Task<IResult> GrantAsync([FromRoute] Guid account)
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await CatalogueDraftEndpoints.ReadAsync<ConfirmComplimentaryGrantV1>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null) return body.Refusal;
        if (!MatchesSession(HttpContext, body.Caller!)) return Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var command = new GrantComplimentaryAccessCommand(body.Caller!, account, body.Value);
        var result = await bus.InvokeAsync<ErrorOr<ComplimentaryGrantOutcome>>(command, CancellationToken.None);
        if (result.IsError) return Problem(HttpContext, result.FirstError);
        Response.Headers.CacheControl = "no-store";
        return Results.Json(result.Value.Result, statusCode: result.Value.Created ? 201 : 200);
    }

    [HttpGet("operations/{operationKey:guid}")]
    public async Task<IResult> RecoverAsync([FromRoute] Guid account, [FromRoute] Guid operationKey)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller || !MatchesSession(HttpContext, caller))
            return Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var query = new RecoverComplimentaryGrantQuery(caller, account, operationKey);
        return Respond(HttpContext, await bus.InvokeAsync<ErrorOr<ComplimentaryGrantResultV1>>(query, HttpContext.RequestAborted));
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
