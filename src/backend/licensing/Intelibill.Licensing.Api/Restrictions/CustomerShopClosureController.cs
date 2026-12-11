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
/// A shop's closure, delegated by the merchant API for an actor rather than an account: the closure itself, the owner's
/// read of an account closure proposal that names the shop, and the owner's notice of it. The verified delegation must
/// name no account and bind each request's action, method and path; a write reads the exact bounded body it names.
/// </summary>
[Route(MerchantBillingDelegationV1.InternalPrefix + "/shops/{shop:guid}/closure")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerShopClosureController(IMessageBus bus) : ControllerBase
{
    [HttpPost]
    public async Task<IResult> CloseAsync([FromRoute] Guid shop)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            null,
            ShopClosuresV1.ShopAction,
            HttpMethods.Post,
            ShopClosuresV1.ShopPath(shop));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<ShopClosureRequestV1>(

            Request,
            proof,
            ShopClosuresV1.BodyLimit,
            ct) is not { } input)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        return MerchantDelegationRequest.Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<ClosureSavedV1>>(
            new CloseShopCommand(
            proof,
            shop,
            input),
            ct));
    }

    [HttpGet("account/{account:guid}/{affiliation:guid}")]
    public async Task<IResult> ReadOwnerProposalAsync(
        [FromRoute] Guid shop,
        [FromRoute] Guid account,
        [FromRoute] Guid affiliation)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(
            HttpContext,
            null,
            ShopClosuresV1.OwnerProposal,
            ShopClosuresV1.OwnerPath(shop, account, affiliation));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<OwnerClosureProposalV1>>(

                new ReadOwnerClosureProposalQuery(proof, account, shop, affiliation),
                HttpContext.RequestAborted));
    }

    [HttpPost("consent")]
    public async Task<IResult> RecordNoticeAsync([FromRoute] Guid shop)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            null,
            ShopClosuresV1.OwnerNotice,
            HttpMethods.Post,
            ShopClosuresV1.NoticePath(shop));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<OwnerClosureNoticeV1>(

            Request,
            proof,
            ShopClosuresV1.BodyLimit,
            ct) is not { } notice)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new RecordOwnerClosureNoticeCommand(proof, shop, notice);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<OwnerClosureProposalV1>>(command, ct));
    }

}
