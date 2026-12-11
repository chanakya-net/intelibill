using ErrorOr;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// Shop affiliation requests, delegated by the merchant API. The verified delegation must bind each request's action,
/// method and path, and name the account except for the shop owner's read; a read carries no body, a request the
/// exact bounded body the digest names.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}/affiliations")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class ShopAffiliationController(IMessageBus bus) : ControllerBase
{
    private const int RequestBodyBytes = 1024;

    [HttpGet]
    public async Task<IResult> ListAsync([FromRoute] Guid account)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            account,
            ShopAffiliationsV1.Read,
            HttpMethods.Get,
            ShopAffiliationsV1.AccountPath(account));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<AccountAffiliationsV1>>(

                new ListShopAffiliationsQuery(proof, account),
                HttpContext.RequestAborted));
    }

    [HttpPost]
    public async Task<IResult> RequestAsync([FromRoute] Guid account)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            ShopAffiliationsV1.Request,
            HttpMethods.Post,
            ShopAffiliationsV1.AccountPath(account));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<RequestShopAffiliationV1>(

            Request,
            proof,
            RequestBodyBytes,
            ct) is not { } body)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new RequestShopAffiliationCommand(proof, account, body);
        return MerchantDelegationRequest.Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<ShopAffiliationRequestV1>>(command, ct),
            StatusCodes.Status201Created);
    }

    [HttpGet("{shop:guid}/{request:guid}/owner")]
    public async Task<IResult> ReadForOwnerAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid shop,
        [FromRoute] Guid request)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            null,
            ShopAffiliationsV1.OwnerRead,
            HttpMethods.Get,
            ShopAffiliationsV1.OwnerPath(account, shop, request));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<ShopAffiliationRequestV1>>(

                new ReadShopAffiliationForOwnerQuery(proof, account, shop, request),
                HttpContext.RequestAborted));
    }
}
