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
/// Provider suspensions of an account or a shop and their release, through a real provider session. Writes and
/// previews need the admin origin, CSRF proof and strict bounded JSON; a pinned console session header must match the
/// cookie's session. Authority and recent MFA are re-checked in the handlers.
/// </summary>
[Route("api/admin/accounts/{account:guid}/restrictions")]
[Authorize(Policy = ProviderSessions.DevicePolicy)]
public sealed class SuspensionController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{
    private const int MaxRequestBytes = 16 * 1024;

    [HttpPost("preview")]
    public async Task<IResult> PreviewAsync([FromRoute] Guid account)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        var body = await ProviderConsoleWrites.ReadAsync<SuspensionSelection>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        if (!ProviderConsoleRequests.MatchesSession(HttpContext, body.Caller!))
        {
            return InvalidSession(HttpContext);
        }

        var command = new PreviewSuspensionCommand(body.Caller!, account, body.Value);
        return Respond(HttpContext, await bus.InvokeAsync<ErrorOr<SuspensionImpact>>(command, HttpContext.RequestAborted));
    }

    [HttpPost]
    public async Task<IResult> SuspendAsync([FromRoute] Guid account)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        var body = await ProviderConsoleWrites.ReadAsync<SuspendAccessCommand>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        if (!ProviderConsoleRequests.MatchesSession(HttpContext, body.Caller!))
        {
            return InvalidSession(HttpContext);
        }

        var command = new ConfirmSuspensionCommand(body.Caller!, account, body.Value);
        // Suspensions and releases complete even if the client disconnects, so a confirmed change is never
        // half-applied: they ignore the request token.
        var result = await bus.InvokeAsync<ErrorOr<SuspensionOutcome>>(command, CancellationToken.None);
        return result.IsError ? LicensingProblems.Problem(
            HttpContext,
            result.FirstError)
            : Respond<SuspensionStatus>(HttpContext, result.Value.Status, result.Value.Created ? 201 : 200);
    }

    [HttpPost("{id:guid}/release/preview")]
    public async Task<IResult> PreviewReleaseAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid id)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        var body = await ProviderConsoleWrites.ReadAsync<ReleasePreviewRequest>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        if (!ProviderConsoleRequests.MatchesSession(HttpContext, body.Caller!))
        {
            return InvalidSession(HttpContext);
        }

        var command = new PreviewSuspensionReleaseCommand(body.Caller!, account, id);
        return Respond(HttpContext, await bus.InvokeAsync<ErrorOr<ReleaseImpact>>(command, HttpContext.RequestAborted));
    }

    [HttpPost("{id:guid}/release")]
    public async Task<IResult> ReleaseAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid id)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        var body = await ProviderConsoleWrites.ReadAsync<ReleaseSuspensionCommand>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        if (!ProviderConsoleRequests.MatchesSession(HttpContext, body.Caller!))
        {
            return InvalidSession(HttpContext);
        }

        var command = new ConfirmSuspensionReleaseCommand(body.Caller!, account, id, body.Value);
        var result = await bus.InvokeAsync<ErrorOr<SuspensionOutcome>>(command, CancellationToken.None);
        return result.IsError ? LicensingProblems.Problem(
            HttpContext,
            result.FirstError)
            : Respond<SuspensionStatus>(HttpContext, result.Value.Status, result.Value.Created ? 201 : 200);
    }

    [HttpGet]
    public async Task<IResult> ListAsync([FromRoute] Guid account) =>
        ProviderSessions.ReadCaller(User) is { } caller && ProviderConsoleRequests.MatchesSession(
            HttpContext,
            caller)
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<SuspensionStatus[]>>(

                new ListSuspensionsQuery(caller, account),
                HttpContext.RequestAborted))
            : InvalidSession(HttpContext);

    [HttpGet("{id:guid}")]
    public async Task<IResult> ReadAsync([FromRoute] Guid account, [FromRoute] Guid id) =>
        ProviderSessions.ReadCaller(User) is { } caller && ProviderConsoleRequests.MatchesSession(
            HttpContext,
            caller)
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<SuspensionStatus>>(

                new ReadSuspensionQuery(caller, account, id),
                HttpContext.RequestAborted))
            : InvalidSession(HttpContext);

    private sealed record ReleasePreviewRequest;

    private static IResult InvalidSession(HttpContext context) =>
        LicensingProblems.Problem(context, Errors.Admin.SessionEnded);

    private static IResult Respond<T>(
        HttpContext context,
        ErrorOr<T> result,
        int status = 200)
    {
        if (result.IsError)
        {
            return LicensingProblems.Problem(context, result.FirstError);
        }

        context.Response.Headers.CacheControl = "no-store";
        return Results.Json(result.Value, statusCode: status);
    }
}
