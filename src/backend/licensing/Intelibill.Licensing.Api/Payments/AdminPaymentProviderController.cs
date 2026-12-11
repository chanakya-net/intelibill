using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Application.Payments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
using static Intelibill.Licensing.Api.AdminIdentities.ProviderConsoleRequests;

namespace Intelibill.Licensing.Api.Payments;

/// <summary>
/// The provider selection for new payment attempts, its recovery, and the routing of one order's attempt, through a
/// real provider session. The selection needs the admin origin, CSRF proof and strict bounded JSON; a pinned console
/// session header must match the cookie's session. Authority and recent MFA are re-checked in the handler.
/// </summary>
[Authorize(Policy = ProviderSessions.PaymentPolicy)]
public sealed class AdminPaymentProviderController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{
    private const string Providers = "api/admin/payment-providers";

    [HttpGet(Providers)]
    public async Task<IResult> ReadAsync() =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<PaymentProviderStatus>>(

                new ReadPaymentProviderStatusQuery(caller),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);

    [HttpPost(Providers + "/selection")]
    public async Task<IResult> SelectAsync()
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refusal)
        {
            return refusal;
        }

        if (Caller(HttpContext) is not { } caller)
        {
            return SessionEnded(HttpContext);
        }

        var body = await ProviderConsoleWrites.ReadAsync<SelectPaymentProvider>(HttpContext, 4096);
        // A started selection completes even if the client disconnects, so a confirmed change is never half-applied: it
        // ignores the request token.
        return body.Refusal ?? Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<PaymentProviderSelectionReceipt>>(

            new SelectPaymentProviderCommand(caller, body.Value),
            CancellationToken.None));
    }

    [HttpGet(Providers + "/operations/{key:guid}")]
    public async Task<IResult> RecoverAsync([FromRoute] Guid key) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<PaymentProviderSelectionReceipt>>(

                new RecoverPaymentProviderSelectionQuery(caller, key),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);

    [HttpGet("api/admin/accounts/{account:guid}/orders/{order:guid}/payment-routing")]
    public async Task<IResult> DetailAsync([FromRoute] Guid account, [FromRoute] Guid order) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<PaymentRoutingDetail>>(

                new ReadPaymentRoutingQuery(caller, account, order),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);
}
