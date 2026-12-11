using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Coverage;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Coverage;

/// <summary>
/// Provider early coverage-replacement review and approval through a real provider session only.
/// Writes require permitted admin origin, CSRF proof, pinned session header and strict bounded JSON;
/// persisted Licensing Manager capability and recent MFA are re-verified inside the handler transaction.
/// </summary>
[Route("api/admin/accounts/{account:guid}/coverage-replacement-exceptions")]
[Authorize(Policy = ProviderSessions.GrantPolicy)]
public sealed class AdminCoverageReplacementExceptionController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{
    private const int MaxRequestBytes = 8 * 1024;

    [HttpGet]
    public async Task<IResult> ListAsync([FromRoute] Guid account)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller || !ProviderConsoleRequests.MatchesSession(HttpContext, caller))
        {
            return Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new ListCoverageExceptionsQuery(caller, account);
        return Respond(HttpContext, await bus.InvokeAsync<ErrorOr<AdminCoverageExceptionListV1>>(query, HttpContext.RequestAborted));
    }

    [HttpPost("{exceptionId:guid}/preview")]
    public async Task<IResult> PreviewAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid exceptionId)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (ProviderSessions.ReadCaller(User) is not { } caller || !ProviderConsoleRequests.MatchesSession(HttpContext, caller))
        {
            return Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var command = new PreviewCoverageExceptionCommand(caller, account, exceptionId);
        // The preview and the approval ignore the request token, as these routes always did: a confirmed approval
        // completes even if the client disconnects, and a preview confirms nothing.
        return Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<AdminCoverageExceptionPreviewV1>>(command, CancellationToken.None));
    }

    [HttpPost("{exceptionId:guid}/approve")]
    public async Task<IResult> ApproveAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid exceptionId)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        var body = await ProviderConsoleWrites.ReadAsync<ApproveCoverageReplacementRequestV1>(HttpContext, MaxRequestBytes);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        if (!ProviderConsoleRequests.MatchesSession(HttpContext, body.Caller!))
        {
            return Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var command = new ApproveCoverageExceptionCommand(body.Caller!, account, exceptionId, body.Value);
        var result = await bus.InvokeAsync<ErrorOr<CoverageExceptionApprovalOutcome>>(command, CancellationToken.None);
        if (result.IsError)
        {
            return Problem(HttpContext, result.FirstError);
        }

        Response.Headers.CacheControl = "no-store";
        return Results.Json(result.Value.Approval, statusCode: result.Value.Created ? 201 : 200);
    }

    [HttpGet("{exceptionId:guid}/operations/{operationKey:guid}")]
    public async Task<IResult> RecoverAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid exceptionId,
        [FromRoute] Guid operationKey)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller || !ProviderConsoleRequests.MatchesSession(HttpContext, caller))
        {
            return Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new RecoverCoverageExceptionApprovalQuery(caller, account, exceptionId, operationKey);
        return Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<AdminCoverageExceptionApprovalV1>>(query, HttpContext.RequestAborted));
    }

    private static IResult Respond<T>(
        HttpContext context,
        ErrorOr<T> result)
    {
        if (result.IsError)
        {
            return Problem(context, result.FirstError);
        }

        context.Response.Headers.CacheControl = "no-store";
        return Results.Json(result.Value);
    }

    private static IResult Problem(HttpContext context, Error error) => LicensingProblems.Problem(context, error);
}
