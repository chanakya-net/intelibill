using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Refunds;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Refunds;

/// <summary>Signed merchant delegation routes for billing-member refund requests (RefundRequest).</summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}/refund-requests")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerRefundRequestController(IMessageBus bus) : ControllerBase
{
    [HttpPost]
    public async Task<IResult> CreateAsync([FromRoute] Guid account)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            RefundRequestsV1.Create,
            HttpMethods.Post,
            RefundRequestsV1.Path(account));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<CreateRefundRequestV1>(

            Request,
            proof,
            RefundRequestsV1.MaxCreateBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        return MerchantDelegationRequest.Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<RefundRequestV1>>(

            new CreateRefundRequestCommand(proof, account, request),
            ct));
    }

    /// <summary>The first page; a cursor in the query binds as it did, and the proof then refuses the query.</summary>
    [HttpGet]
    public Task<IResult> ListAsync([FromRoute] Guid account, [FromQuery] Guid? after = null) => ListPageAsync(account, after);

    [HttpGet("after/{after:guid}")]
    public Task<IResult> ListAfterAsync([FromRoute] Guid account, [FromRoute] Guid? after = null) => ListPageAsync(account, after);

    private async Task<IResult> ListPageAsync(Guid account, Guid? after) =>
        MerchantDelegationRequest.ReadGetProof(
            HttpContext,
            account,
            RefundRequestsV1.List,
            RefundRequestsV1.ListPath(account, after)) is { } proof
            ? MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<RefundRequestPageV1>>(

                new ListRefundRequestsQuery(proof, account, after),
                HttpContext.RequestAborted))
            : MerchantDelegationRequest.Invalid(HttpContext);

}
