using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Api.Mvc;
using Intelibill.Licensing.Application.Refunds;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
using static Intelibill.Licensing.Api.AdminIdentities.ProviderConsoleRequests;

namespace Intelibill.Licensing.Api.Refunds;

/// <summary>
/// Per-account provider view of customer refund requests: read-only intake (RefundRequest) and the Billing approval of one
/// request with its reserved amount and explicit access treatment (RefundApproval). Every answer is no-store.
/// </summary>
[Route("api/admin/accounts/{account:guid}/refund-requests")]
[Authorize(Policy = ProviderSessions.PaymentPolicy)]
public sealed class AdminRefundRequestController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{
    private sealed record RefundControl(string? Outcome);

    [HttpGet]
    public async Task<IResult> IntakeAsync([FromRoute] Guid account, [FromQuery] Guid? after, [FromQuery] Guid? request) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<RefundIntakePage>>(

                new ListRefundIntakeQuery(caller, account, after, request),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);

    [HttpPost("{request:guid}/reconcile")]
    public Task<IResult> ReconcileAsync([FromRoute] Guid account, [FromRoute] Guid request) =>
        RecheckAsync(account, request, outcome => outcome is null);

    [LocalOnly]
    [HttpPost("{request:guid}/simulator")]
    public Task<IResult> SimulateAsync([FromRoute] Guid account, [FromRoute] Guid request) =>
        RecheckAsync(
            account,
            request,
            outcome => outcome is "Timeout" or "Delayed" or "Processed" or "Pending" or "Failed" or "Mismatch");

    [HttpPost("{request:guid}/approval-preview")]
    public async Task<IResult> PreviewAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid request)
    {
        HttpContext.Response.Headers.CacheControl = "no-store";
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (Caller(HttpContext) is not { } caller)
        {
            return SessionEnded(HttpContext);
        }

        var body = await ProviderConsoleWrites.ReadAsync<PreviewRefundApproval>(HttpContext, RefundApprovalRules.MaxCommandBytes);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        var result = await bus.InvokeAsync<ErrorOr<RefundApprovalPreview>>(

            new PreviewRefundApprovalCommand(caller, account, request, body.Value),
            HttpContext.RequestAborted);
        if (result.IsError && result.FirstError.Metadata?.GetValueOrDefault("remainingAmountPaise") is long remaining)
        {
            return Results.Problem(
                statusCode: 409,
                title: result.FirstError.Description,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = result.FirstError.Code,
                    ["traceId"] = HttpContext.TraceIdentifier,
                    ["remainingAmountPaise"] = remaining
                });
        }

        return Respond(HttpContext, result);
    }

    // The write is never cancelled by a dropped connection: a committed approval stays recoverable by its key.
    [HttpPost("{request:guid}/approvals")]
    public async Task<IResult> ApproveAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid request)
    {
        HttpContext.Response.Headers.CacheControl = "no-store";
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (Caller(HttpContext) is not { } caller)
        {
            return SessionEnded(HttpContext);
        }

        var body = await ProviderConsoleWrites.ReadAsync<ApproveRefund>(HttpContext, RefundApprovalRules.MaxCommandBytes);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        var result = await bus.InvokeAsync<ErrorOr<RefundApprovalOutcome>>(

            new ApproveRefundCommand(caller, account, request, body.Value),
            CancellationToken.None);
        if (result.IsError)
        {
            return LicensingProblems.Problem(HttpContext, result.FirstError);
        }

        return Respond<RefundApprovalReceipt>(
            HttpContext,
            result.Value.Receipt,
            result.Value.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK);
    }

    [HttpGet("{request:guid}/approvals/operations/{operationKey:guid}")]
    public async Task<IResult> RecoverAsync([FromRoute] Guid account, [FromRoute] Guid request, [FromRoute] Guid operationKey) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<RefundApprovalReceipt>>(

                new RecoverRefundApprovalQuery(caller, account, request, operationKey),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);

    // The reconcile and simulator routes differ only in the outcome their body may name.
    private async Task<IResult> RecheckAsync(
        Guid account,
        Guid request,
        Func<string?, bool> allowed)
    {
        HttpContext.Response.Headers.CacheControl = "no-store";
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (Caller(HttpContext) is not { } caller)
        {
            return SessionEnded(HttpContext);
        }

        var body = await ProviderConsoleWrites.ReadAsync<RefundControl>(HttpContext, 512);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        var outcome = body.Value?.Outcome;
        if (!allowed(outcome))
        {
            return Results.BadRequest();
        }

        return Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<bool>>(

            new RecheckRefundRequestCommand(caller, account, request, outcome),
            HttpContext.RequestAborted));
    }
}
