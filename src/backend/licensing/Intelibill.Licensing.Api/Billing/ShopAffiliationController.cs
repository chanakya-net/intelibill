using Intelibill.Licensing.Application.Coverage;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// Shop affiliation requests, delegated by the merchant API. The verified delegation must bind each request's action,
/// method and path, and name the account except for the shop owner's read; a read carries no body, a request the
/// exact bounded body the digest names.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}/affiliations")]
[Authorize(Policy = CustomerBillingEndpoints.DelegationPolicy)]
public sealed class ShopAffiliationController(ShopAffiliationHandlers handlers) : ControllerBase
{
    private const int RequestBodyBytes = 1024;

    [HttpGet]
    public async Task<IResult> ListAsync([FromRoute] Guid account)
    {
        var proof = MerchantDelegationRequest.BindEmpty(HttpContext, account, ShopAffiliationsV1.Read, HttpMethods.Get,
            ShopAffiliationsV1.AccountPath(account));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(HttpContext, await handlers.ListAsync(proof, account, HttpContext.RequestAborted));
    }

    [HttpPost]
    public async Task<IResult> RequestAsync([FromRoute] Guid account)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(HttpContext, account, ShopAffiliationsV1.Request, HttpMethods.Post,
            ShopAffiliationsV1.AccountPath(account));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<RequestShopAffiliationV1>(
                Request, proof, RequestBodyBytes, ct) is not { } body)
            return MerchantDelegationRequest.Invalid(HttpContext);

        return MerchantDelegationRequest.Respond(HttpContext, await handlers.RequestAsync(proof, account, body, ct),
            StatusCodes.Status201Created);
    }

    [HttpGet("{shop:guid}/{request:guid}/owner")]
    public async Task<IResult> ReadForOwnerAsync([FromRoute] Guid account, [FromRoute] Guid shop, [FromRoute] Guid request)
    {
        var proof = MerchantDelegationRequest.BindEmpty(HttpContext, null, ShopAffiliationsV1.OwnerRead, HttpMethods.Get,
            ShopAffiliationsV1.OwnerPath(account, shop, request));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext, await handlers.ReadForOwnerAsync(proof, account, shop, request, HttpContext.RequestAborted));
    }
}
