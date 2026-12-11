using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
using static Intelibill.Licensing.Api.AdminIdentities.ProviderConsoleRequests;

namespace Intelibill.Licensing.Api.Payments;

/// <summary>
/// The payment confirmations issued for one order and their downloadable documents, through a real provider session; a
/// pinned console session header must match the cookie's session. Authority is re-checked in the handler.
/// </summary>
[Route("api/admin/accounts/{account:guid}/orders/{order:guid}/payment-confirmations")]
[Authorize(Policy = ProviderSessions.PaymentPolicy)]
public sealed class AdminPaymentConfirmationController(IMessageBus bus) : ControllerBase
{
    [HttpGet]
    public Task<IResult> ListAsync([FromRoute] Guid account, [FromRoute] Guid order, [FromQuery] Guid? after) =>
        ReadPageAsync(account, order, after);

    // The same read as the first page; the cursor comes from the path, and a query cursor is ignored.
    [HttpGet("after/{after:guid}")]
    public Task<IResult> ListAfterAsync([FromRoute] Guid account, [FromRoute] Guid order, [FromRoute] Guid? after) =>
        ReadPageAsync(account, order, after);

    [HttpGet("{id:guid}/document")]
    public async Task<IResult> DocumentAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order,
        [FromRoute] Guid id)
    {
        if (Caller(HttpContext) is not { } caller)
        {
            return SessionEnded(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<PaymentConfirmationDocument>>(

            new ReadPaymentConfirmationDocumentQuery(caller, account, order, id),
            HttpContext.RequestAborted);
        if (result.IsError)
        {
            return LicensingProblems.Problem(HttpContext, result.FirstError);
        }

        return PaymentConfirmationAttachments.Attachment(HttpContext, result.Value, id);
    }

    private async Task<IResult> ReadPageAsync(Guid account, Guid order, Guid? after) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<PaymentConfirmationV1[]>>(

                new ListPaymentConfirmationsQuery(caller, account, order, after),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);
}
