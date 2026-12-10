using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Restrictions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.Restrictions;

/// <summary>
/// Provider suspensions of an account or a shop and their release, through a real provider session. Writes and
/// previews need the admin origin, CSRF proof and strict bounded JSON; a pinned console session header must match the
/// cookie's session. Authority and recent MFA are re-checked in the handlers.
/// </summary>
[Route("api/admin/accounts/{account:guid}/restrictions")]
[Authorize(Policy = ProviderSessions.DevicePolicy)]
public sealed class SuspensionController(AdminSignInHttp http, SuspendAccessHandler access,
    ReleaseSuspensionHandler release) : ControllerBase
{
    private const int MaxRequestBytes = 16 * 1024;

    [HttpPost("preview")]
    public async Task<IResult> PreviewAsync([FromRoute] Guid account)
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await CatalogueDraftEndpoints.ReadAsync<SuspensionSelection>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null) return body.Refusal;
        if (!MatchesSession(HttpContext, body.Caller!)) return InvalidSession(HttpContext);
        return Respond(HttpContext, await access.PreviewAsync(body.Caller!, account, body.Value, HttpContext.RequestAborted));
    }

    [HttpPost]
    public async Task<IResult> SuspendAsync([FromRoute] Guid account)
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await CatalogueDraftEndpoints.ReadAsync<SuspendAccessCommand>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null) return body.Refusal;
        if (!MatchesSession(HttpContext, body.Caller!)) return InvalidSession(HttpContext);
        var result = await access.SuspendAsync(body.Caller!, account, body.Value, CancellationToken.None);
        return result.IsError ? CatalogueDraftEndpoints.Problem(HttpContext, result.FirstError)
            : Respond<SuspensionStatus>(HttpContext, result.Value.Status, result.Value.Created ? 201 : 200);
    }

    [HttpPost("{id:guid}/release/preview")]
    public async Task<IResult> PreviewReleaseAsync([FromRoute] Guid account, [FromRoute] Guid id)
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await CatalogueDraftEndpoints.ReadAsync<ReleasePreviewRequest>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null) return body.Refusal;
        if (!MatchesSession(HttpContext, body.Caller!)) return InvalidSession(HttpContext);
        return Respond(HttpContext, await release.PreviewAsync(body.Caller!, account, id, HttpContext.RequestAborted));
    }

    [HttpPost("{id:guid}/release")]
    public async Task<IResult> ReleaseAsync([FromRoute] Guid account, [FromRoute] Guid id)
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await CatalogueDraftEndpoints.ReadAsync<ReleaseSuspensionCommand>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null) return body.Refusal;
        if (!MatchesSession(HttpContext, body.Caller!)) return InvalidSession(HttpContext);
        var result = await release.ReleaseAsync(body.Caller!, account, id, body.Value, CancellationToken.None);
        return result.IsError ? CatalogueDraftEndpoints.Problem(HttpContext, result.FirstError)
            : Respond<SuspensionStatus>(HttpContext, result.Value.Status, result.Value.Created ? 201 : 200);
    }

    [HttpGet]
    public async Task<IResult> ListAsync([FromRoute] Guid account) =>
        ProviderSessions.ReadCaller(User) is { } caller && MatchesSession(HttpContext, caller)
            ? Respond(HttpContext, await access.ListAsync(caller, account, HttpContext.RequestAborted))
            : InvalidSession(HttpContext);

    [HttpGet("{id:guid}")]
    public async Task<IResult> ReadAsync([FromRoute] Guid account, [FromRoute] Guid id) =>
        ProviderSessions.ReadCaller(User) is { } caller && MatchesSession(HttpContext, caller)
            ? Respond(HttpContext, await access.ReadAsync(caller, account, id, HttpContext.RequestAborted))
            : InvalidSession(HttpContext);

    private sealed record ReleasePreviewRequest;

    private static bool MatchesSession(HttpContext context, AdminSessionCaller caller) =>
        !context.Request.Headers.TryGetValue("X-Admin-Session", out var header)
        || Guid.TryParse(header.ToString(), out var sessionId) && sessionId == caller.SessionId;

    private static IResult InvalidSession(HttpContext context) =>
        CatalogueDraftEndpoints.Problem(context, AdminRefreshErrors.SessionEnded);

    private static IResult Respond<T>(HttpContext context, ErrorOr<T> result, int status = 200)
    {
        if (result.IsError) return CatalogueDraftEndpoints.Problem(context, result.FirstError);
        context.Response.Headers.CacheControl = "no-store";
        return Results.Json(result.Value, statusCode: status);
    }
}
