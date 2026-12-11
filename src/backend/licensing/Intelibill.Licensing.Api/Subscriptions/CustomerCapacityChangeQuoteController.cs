using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Subscriptions;

/// <summary>
/// Owner capacity-increase quotes (CapacityIncreaseQuote), delegated by the merchant API: the quote, its order and the
/// shops it froze. The verified delegation must name the account and bind each request's action, method and path; a
/// write reads the exact bounded body the digest names. Answers are written with <c>Results.Ok</c>, as before.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}/subscriptions/{term:guid}/capacity-change-quotes")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerCapacityChangeQuoteController(IMessageBus bus) : ControllerBase
{
    [HttpPost]
    public async Task<IResult> CreateAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            CapacityChangeQuotesV1.Create,
            HttpMethods.Post,
            CapacityChangeQuotesV1.Path(account, term));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<CreateCapacityChangeQuoteV1>(

            Request,
            proof,
            CapacityChangeQuotesV1.MaxCreateBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new CreateCapacityChangeQuoteCommand(proof, account, term, request);
        var result = await bus.InvokeAsync<ErrorOr<CapacityChangeQuoteCreation>>(command, ct);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value.Quote);
    }

    [HttpPost("{quote:guid}/order")]
    public async Task<IResult> ConvertAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid quote)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            CheckoutOrdersV1.Create,
            HttpMethods.Post,
            CapacityChangeQuotesV1.OrderPath(account, term, quote));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<ConvertCapacityQuoteV1>(

            Request,
            proof,
            CapacityChangeQuotesV1.MaxCreateBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new ConvertCapacityQuoteCommand(proof, account, term, quote, request);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<CheckoutQuoteV1>>(command, ct));
    }

    /// <summary>The first page; a cursor in the query binds as it did, and the proof then refuses the query.</summary>
    [HttpGet("{quote:guid}/shops")]
    public Task<IResult> ReadShopsAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid quote,
        [FromQuery] Guid? after = null) =>
        ReadShopPageAsync(account, term, quote, after);

    [HttpGet("{quote:guid}/shops/after/{after:guid}")]
    public Task<IResult> ReadShopsAfterAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid quote,
        [FromRoute] Guid? after) =>
        ReadShopPageAsync(account, term, quote, after);

    private async Task<IResult> ReadShopPageAsync(
        Guid account,
        Guid term,
        Guid quote,
        Guid? after)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(
            HttpContext,
            account,
            CapacityChangeQuotesV1.Shops,
            CapacityChangeQuotesV1.ShopsPath(account, term, quote, after));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CapacityChangeShopPageV1>>(

                new ReadCapacityChangeShopsQuery(proof, account, term, quote, after),
                HttpContext.RequestAborted));
    }

}
