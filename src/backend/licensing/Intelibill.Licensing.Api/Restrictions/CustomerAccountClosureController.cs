using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Restrictions;

/// <summary>
/// An account's closure, delegated by the merchant API: its state, the owner's proposal and its confirmation. The
/// verified delegation must name the account and bind each request's action, method and path; a write reads the exact
/// bounded body it names.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}/closures")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerAccountClosureController(IMessageBus bus) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> ReadAsync([FromRoute] Guid account)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(
            HttpContext,
            account,
            ShopClosuresV1.AccountRead,
            ShopClosuresV1.AccountPath(account));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<AccountClosureStateV1>>(

                new ReadAccountClosureQuery(proof, account),
                HttpContext.RequestAborted));
    }

    [HttpPost]
    public async Task<IResult> ProposeAsync([FromRoute] Guid account)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            ShopClosuresV1.Propose,
            HttpMethods.Post,
            ShopClosuresV1.AccountPath(account));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<ProposeAccountClosureV1>(

            Request,
            proof,
            ShopClosuresV1.BodyLimit,
            ct) is not { } input)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new ProposeAccountClosureCommand(proof, account, input);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<AccountClosureProposalV1>>(command, ct));
    }

    [HttpPost("{proposal:guid}/confirm")]
    public async Task<IResult> ConfirmAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid proposal)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            ShopClosuresV1.Confirm,
            HttpMethods.Post,
            ShopClosuresV1.ConfirmPath(account, proposal));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<ConfirmAccountClosureV1>(

            Request,
            proof,
            ShopClosuresV1.BodyLimit,
            ct) is not { } input)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new ConfirmAccountClosureCommand(proof, account, proposal, input);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<ClosureSavedV1>>(command, ct));
    }

}
