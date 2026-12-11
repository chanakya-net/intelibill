using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Status;

/// <summary>
/// Private signed status reads under the existing no-store delegation boundary. The assertion must name exactly
/// this action, method, canonical path and an empty body; the shop read is actor-scoped and carries no account.
/// </summary>
[Route(MerchantBillingDelegationV1.InternalPrefix)]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerSubscriptionStatusController(IMessageBus bus) : ControllerBase
{
    [HttpGet("shops/{shop:guid}/status")]
    public async Task<IResult> ReadShopAsync([FromRoute] Guid shop)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(
            HttpContext,
            null,
            SubscriptionStatusV1.ShopRead,
            SubscriptionStatusV1.ShopPath(shop));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<ShopSubscriptionStatusV1>>(

                new ReadCustomerShopStatusQuery(proof, shop),
                HttpContext.RequestAborted));
    }

    // The first page reads no cursor at all: unlike the other first pages, an after value in its query is not bound.
    [HttpGet("accounts/{account:guid}/subscriptions")]
    public Task<IResult> ReadAccountAsync([FromRoute] Guid account) => ReadAccountPageAsync(account, null);

    [HttpGet("accounts/{account:guid}/subscriptions/after/{after:guid}")]
    public Task<IResult> ReadAccountAfterAsync([FromRoute] Guid account, [FromRoute] Guid after) =>
        ReadAccountPageAsync(account, after);

    private async Task<IResult> ReadAccountPageAsync(
        Guid account,
        Guid? after)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(
            HttpContext,
            account,
            SubscriptionStatusV1.AccountRead,
            SubscriptionStatusV1.AccountPath(account, after));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<AccountSubscriptionStatusV1>>(

                new ReadCustomerAccountStatusQuery(proof, account, after),
                HttpContext.RequestAborted));
    }

}
