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
/// Provider review and approval of coverage transfers between billing accounts, through a real provider session only.
/// Writes need the admin origin, CSRF proof and strict bounded JSON; a pinned console session header must match the
/// cookie's session. The Licensing Manager grant and recent MFA are re-checked in the handler.
/// </summary>
[Route("api/admin/accounts/{account:guid}/coverage-transfers")]
[Authorize(Policy = ProviderSessions.GrantPolicy)]
public sealed class AdminCoverageTransferController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{

    [HttpGet]
    public async Task<IResult> ListAsync([FromRoute] Guid account)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller || !ProviderConsoleRequests.MatchesSession(HttpContext, caller))
        {
            return Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new ListCoverageTransfersQuery(caller, account);
        return Respond(HttpContext, await bus.InvokeAsync<ErrorOr<TransferSummary[]>>(query, HttpContext.RequestAborted));
    }

    [HttpPost("{transferId:guid}/approve")]
    public async Task<IResult> ApproveAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid transferId)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        var body = await ProviderConsoleWrites.ReadAsync<TransferApprovalRequest>(HttpContext, 8192);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        if (!ProviderConsoleRequests.MatchesSession(HttpContext, body.Caller!))
        {
            return Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var command = new ApproveCoverageTransferCommand(body.Caller!, account, transferId, body.Value);
        // The approval and the preview ignore the request token, as these routes always did: a confirmed approval
        // completes even if the client disconnects, and a preview confirms nothing.
        var result = await bus.InvokeAsync<ErrorOr<StoredTransferApproval>>(command, CancellationToken.None);
        if (result.IsError)
        {
            return Problem(HttpContext, result.FirstError);
        }

        Response.Headers.CacheControl = "no-store";
        return Results.Json(result.Value.Approval, statusCode: result.Value.Created ? 201 : 200);
    }

    [HttpGet("{transferId:guid}/operations/{operationKey:guid}")]
    public async Task<IResult> RecoverAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid transferId,
        [FromRoute] Guid operationKey)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller || !ProviderConsoleRequests.MatchesSession(HttpContext, caller))
        {
            return Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new RecoverCoverageTransferApprovalQuery(caller, account, transferId, operationKey);
        return Respond(HttpContext, await bus.InvokeAsync<ErrorOr<TransferApproval>>(query, HttpContext.RequestAborted));
    }

    [HttpPost("{transferId:guid}/preview")]
    public async Task<IResult> PreviewAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid transferId)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (ProviderSessions.ReadCaller(User) is not { } caller || !ProviderConsoleRequests.MatchesSession(HttpContext, caller))
        {
            return Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var command = new PreviewCoverageTransferCommand(caller, account, transferId);
        return Respond(HttpContext, await bus.InvokeAsync<ErrorOr<TransferReview>>(command, CancellationToken.None));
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
