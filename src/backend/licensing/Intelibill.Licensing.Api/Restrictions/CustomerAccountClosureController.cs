using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.Restrictions;

/// <summary>
/// An account's closure, delegated by the merchant API: its state, the owner's proposal and its confirmation. The
/// verified delegation must name the account and bind each request's action, method and path; a write reads the exact
/// bounded body it names.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}/closures")]
[Authorize(Policy = CustomerBillingEndpoints.DelegationPolicy)]
public sealed class CustomerAccountClosureController(CloseShopHandler handler) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> ReadAsync([FromRoute] Guid account)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(HttpContext, account, ShopClosuresV1.AccountRead,
            ShopClosuresV1.AccountPath(account));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : Answer(await handler.ReadAccountStateAsync(proof, account, HttpContext.RequestAborted));
    }

    [HttpPost]
    public async Task<IResult> ProposeAsync([FromRoute] Guid account)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(HttpContext, account, ShopClosuresV1.Propose, HttpMethods.Post,
            ShopClosuresV1.AccountPath(account));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<ProposeAccountClosureV1>(
                Request, proof, ShopClosuresV1.BodyLimit, ct) is not { } input)
            return MerchantDelegationRequest.Invalid(HttpContext);

        return Answer(await handler.ProposeAsync(proof, account, input, ct));
    }

    [HttpPost("{proposal:guid}/confirm")]
    public async Task<IResult> ConfirmAsync([FromRoute] Guid account, [FromRoute] Guid proposal)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(HttpContext, account, ShopClosuresV1.Confirm, HttpMethods.Post,
            ShopClosuresV1.ConfirmPath(account, proposal));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<ConfirmAccountClosureV1>(
                Request, proof, ShopClosuresV1.BodyLimit, ct) is not { } input)
            return MerchantDelegationRequest.Invalid(HttpContext);

        return Answer(await handler.ConfirmAccountAsync(proof, account, proposal, input, ct));
    }

    private IResult Answer<T>(ErrorOr<T> result) =>
        result.IsError ? CustomerBillingEndpoints.Failure(HttpContext, result.FirstError) : Results.Json(result.Value);
}
