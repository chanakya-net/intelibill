using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Application.Trials;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.Trials;

/// <summary>
/// The shop trial preview, delegated by the merchant API. The verified delegation is actor-scoped and must bind this
/// bodiless GET and the shop's path.
/// </summary>
[Route(MerchantBillingDelegationV1.InternalPrefix + "/shops/{shop:guid}/trial")]
[Authorize(Policy = CustomerBillingEndpoints.DelegationPolicy)]
public sealed class ShopTrialController(StartTrialHandler handler) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> PreviewAsync([FromRoute] Guid shop)
    {
        var proof = MerchantDelegationRequest.ReadProof(HttpContext, null, ShopTrialsV1.PreviewAction, ShopTrialsV1.PreviewPath(shop));
        if (proof is null || shop == Guid.Empty)
            return MerchantDelegationRequest.Invalid(HttpContext);

        var result = await handler.PreviewAsync(proof, shop, HttpContext.RequestAborted);
        return result.IsError ? CustomerBillingEndpoints.Failure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }
}
