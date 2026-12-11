using ErrorOr;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// The merchant's check of the actor's live access to one billing account. The verified delegation must name the
/// account and bind this bodiless GET before the access is authorised.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{accountId:guid}/access")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerBillingAccessController(IMessageBus bus) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> ReadAsync([FromRoute] Guid accountId)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            accountId,
            MerchantBillingDelegationV1.ReadAccount,
            HttpMethods.Get,
            MerchantBillingDelegationV1.AccountAccessPath(accountId));
        if (proof is null)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<BillingAccountAccessV1>>(

            new ReadBillingAccountAccessQuery(proof),
            HttpContext.RequestAborted);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }
}
