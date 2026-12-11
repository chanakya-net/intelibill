using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Payments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
using static Intelibill.Licensing.Api.AdminIdentities.ProviderConsoleRequests;

namespace Intelibill.Licensing.Api.Payments;

/// <summary>
/// Provider confirmation of an offline payment for one accepted order: the order view, the preview, the confirmation, its
/// recovery and the receipt's protected evidence, through a real provider session. Writes need the admin origin, CSRF
/// proof and strict bounded JSON; a pinned console session header must match the cookie's session. Authority and recent
/// MFA are re-checked in the handler.
/// </summary>
[Route("api/admin/accounts/{account:guid}/orders/{order:guid}/manual-payments")]
[Authorize(Policy = ProviderSessions.PaymentPolicy)]
public sealed class AdminManualPaymentController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> ReadAsync([FromRoute] Guid account, [FromRoute] Guid order, [FromQuery] Guid? after) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<ManualPaymentView>>(

                new ReadManualPaymentQuery(caller, account, order, after),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);

    [HttpPost("preview")]
    public async Task<IResult> PreviewAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (Caller(HttpContext) is not { } caller)
        {
            return SessionEnded(HttpContext);
        }

        var body = await ProviderConsoleWrites.ReadAsync<ConfirmManualPayment>(HttpContext, 4096);
        return body.Refusal
            ?? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<ManualPaymentPreview>>(

                new PreviewManualPaymentCommand(caller, account, order, body.Value),
                HttpContext.RequestAborted));
    }

    [HttpPost]
    public async Task<IResult> ConfirmAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (Caller(HttpContext) is not { } caller)
        {
            return SessionEnded(HttpContext);
        }

        var body = await ProviderConsoleWrites.ReadAsync<ConfirmManualPayment>(HttpContext, 4096);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }
        // A started confirmation completes even if the client disconnects, so a confirmed change is never half-applied:
        // it ignores the request token.
        var result = await bus.InvokeAsync<ErrorOr<ManualPaymentOutcome>>(

            new ConfirmManualPaymentCommand(caller, account, order, body.Value),
            CancellationToken.None);
        if (result.IsError)
        {
            return LicensingProblems.Problem(HttpContext, result.FirstError);
        }

        return Respond<ManualPaymentReceipt>(HttpContext, result.Value.Receipt, result.Value.Created ? 201 : 200);
    }

    [HttpGet("operations/{operationKey:guid}")]
    public async Task<IResult> RecoverAsync([FromRoute] Guid account, [FromRoute] Guid order, [FromRoute] Guid operationKey) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<ManualPaymentReceipt>>(

                new RecoverManualPaymentQuery(caller, account, order, operationKey),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);

    [HttpGet("receipts/{receipt:guid}/evidence")]
    public async Task<IResult> EvidenceAsync([FromRoute] Guid account, [FromRoute] Guid order, [FromRoute] Guid receipt) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<ManualPaymentEvidenceDetails>>(

                new ReadManualPaymentEvidenceQuery(caller, account, order, receipt),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);
}
