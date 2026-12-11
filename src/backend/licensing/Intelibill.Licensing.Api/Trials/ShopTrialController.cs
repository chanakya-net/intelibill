using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Trials;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Trials;

/// <summary>
/// The shop trial preview, delegated by the merchant API. The verified delegation is actor-scoped and must bind this
/// bodiless GET and the shop's path.
/// </summary>
[Route(MerchantBillingDelegationV1.InternalPrefix + "/shops/{shop:guid}/trial")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class ShopTrialController(IMessageBus bus) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> PreviewAsync([FromRoute] Guid shop)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(HttpContext, null, ShopTrialsV1.PreviewAction, ShopTrialsV1.PreviewPath(shop));
        if (proof is null || shop == Guid.Empty)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<ShopTrialPreviewV1>>(new PreviewShopTrialQuery(proof, shop), HttpContext.RequestAborted);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }
}
