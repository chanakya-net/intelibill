using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Restrictions;

/// <summary>
/// An owner's request to reopen a closed shop, delegated by the merchant API for an actor rather than an account: the
/// closures the owner may ask to reopen, and the owner's consent to one. The verified delegation must name no account
/// and bind each request's action, method and path; each reads the exact bounded body it names.
/// </summary>
[Route(MerchantBillingDelegationV1.InternalPrefix + "/shops/{shop:guid}/reopening-requests")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerShopReopeningRequestController(IMessageBus bus) : ControllerBase
{
    [HttpPost]
    public async Task<IResult> ListTargetsAsync([FromRoute] Guid shop)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            null,
            ReopeningRequestsV1.Discover,
            HttpMethods.Post,
            ReopeningRequestsV1.Path(shop));
        if (proof is null || await ReadRequestAsync(proof, ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var query = new ListShopReopeningChoicesQuery(proof, shop, request);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<ReopeningChoiceV1[]>>(query, ct));
    }

    [HttpPost("{closure:guid}")]
    public async Task<IResult> RecordConsentAsync(
        [FromRoute] Guid shop,
        [FromRoute] Guid closure)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            null,
            ReopeningRequestsV1.Consent,
            HttpMethods.Post,
            $"{ReopeningRequestsV1.Path(shop)}/{closure:D}");
        if (proof is null || await ReadRequestAsync(proof, ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new RecordReopeningConsentCommand(proof, shop, closure, request);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<ReopeningConsentV1>>(command, ct));
    }

    private Task<ReopeningOwnerRequestV1?> ReadRequestAsync(VerifiedBillingDelegation proof, CancellationToken ct) =>
        MerchantDelegationRequest.ReadBoundBodyAsync<ReopeningOwnerRequestV1>(Request, proof, ShopClosuresV1.BodyLimit, ct);

}
