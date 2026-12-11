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
/// Provider review of unmatched captured or manual payments for one account: the case list, one case, the decision and
/// its recovery, through a real provider session. The decision needs the admin origin, CSRF proof and strict bounded
/// JSON; a pinned console session header must match the cookie's session. Authority and recent MFA are re-checked in
/// the handler.
/// </summary>
[Route("api/admin/accounts/{account:guid}/payment-reviews")]
[Authorize(Policy = ProviderSessions.PaymentPolicy)]
public sealed class AdminPaymentReviewController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> ListAsync([FromRoute] Guid account, [FromQuery] Guid? order, [FromQuery] Guid? after) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<IReadOnlyList<UnmatchedPayment>>>(

                new ListPaymentReviewsQuery(caller, account, order, after),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);

    [HttpGet("{id:guid}")]
    public async Task<IResult> DetailAsync([FromRoute] Guid account, [FromRoute] Guid id, [FromQuery] Guid? after) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<PaymentReviewDetail>>(

                new ReadPaymentReviewQuery(caller, account, id, after),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);

    [HttpPost("{id:guid}/decisions")]
    public async Task<IResult> DecideAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid id)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (Caller(HttpContext) is not { } caller)
        {
            return SessionEnded(HttpContext);
        }

        var body = await ProviderConsoleWrites.ReadAsync<ReviewPaymentCommand>(HttpContext, 4096);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }
        // A started decision completes even if the client disconnects, so a confirmed change is never half-applied: it
        // ignores the request token.
        var result = await bus.InvokeAsync<ErrorOr<PaymentReviewOutcome>>(

            new DecidePaymentReviewCommand(caller, account, id, body.Value),
            CancellationToken.None);
        return result.IsError ? LicensingProblems.Problem(
            HttpContext,
            result.FirstError)
            : Respond<PaymentReviewDecision>(HttpContext, result.Value.Decision, result.Value.Created ? 201 : 200);
    }

    [HttpGet("{id:guid}/operations/{key:guid}")]
    public async Task<IResult> RecoverAsync([FromRoute] Guid account, [FromRoute] Guid id, [FromRoute] Guid key) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<PaymentReviewDecision>>(

                new RecoverPaymentReviewDecisionQuery(caller, account, id, key),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);
}
