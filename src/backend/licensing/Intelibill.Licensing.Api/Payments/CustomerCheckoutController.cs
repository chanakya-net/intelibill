using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Payments;

/// <summary>
/// Checkout orders, delegated by the merchant API: a quote, its acceptance, their recovery by operation key and the
/// shops an order can or does cover. The verified delegation must name the account and bind each request's action,
/// method and path; a read carries no body, a write the exact bounded body the digest names.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}/orders")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerCheckoutController(IMessageBus bus) : ControllerBase
{
    [HttpPost]
    public async Task<IResult> CreateAsync([FromRoute] Guid account)
    {
        var ct = HttpContext.RequestAborted;
        var proof = PostProof(account, CheckoutOrdersV1.Create, CheckoutOrdersV1.Path(account));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<CreateCheckoutQuoteV1>(

            Request,
            proof,
            CheckoutOrdersV1.MaxCreateBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<CheckoutQuoteCreation>>(

            new CreateCheckoutOrderCommand(proof, account, request),
            ct);
        return result.IsError
            ? LicensingProblems.MerchantFailure(
                HttpContext,
                result.FirstError)
            : Results.Json(
                result.Value.Quote,
                statusCode: result.Value.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK);
    }

    [HttpGet("{order:guid}")]
    public async Task<IResult> DetailAsync([FromRoute] Guid account, [FromRoute] Guid order) =>
        ReadProof(account, CheckoutOrdersV1.Read, CheckoutOrdersV1.DetailPath(account, order)) is { } proof
            ? MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CheckoutQuoteV1>>(

                new ReadCheckoutOrderQuery(proof, account, order, null),
                HttpContext.RequestAborted))
            : MerchantDelegationRequest.Invalid(HttpContext);

    [HttpPost("{order:guid}/accept")]
    public async Task<IResult> AcceptAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order)
    {
        var ct = HttpContext.RequestAborted;
        var proof = PostProof(account, CheckoutOrdersV1.Accept, CheckoutOrdersV1.AcceptPath(account, order));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<AcceptCheckoutQuoteV1>(

            Request,
            proof,
            CheckoutOrdersV1.MaxAcceptBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        return MerchantDelegationRequest.Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<CheckoutQuoteV1>>(

            new AcceptCheckoutOrderCommand(proof, account, order, request),
            ct));
    }

    [HttpGet("operations/{kind}/{key:guid}")]
    public async Task<IResult> RecoverAsync([FromRoute] Guid account, [FromRoute] string kind, [FromRoute] Guid key) =>
        ReadProof(account, CheckoutOrdersV1.Recover, CheckoutOrdersV1.OperationPath(account, kind, key)) is { } proof
            ? MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CheckoutQuoteV1>>(

                new ReadCheckoutOrderQuery(proof, account, key, kind),
                HttpContext.RequestAborted))
            : MerchantDelegationRequest.Invalid(HttpContext);

    /// <summary>The first page; a cursor in the query binds as it did, and the proof then refuses the query.</summary>
    [HttpGet("eligible-shops")]
    public Task<IResult> CandidatesAsync([FromRoute] Guid account, [FromQuery] Guid? after = null) =>
        ReadCandidatesAsync(account, after);

    [HttpGet("eligible-shops/after/{after:guid}")]
    public Task<IResult> CandidatesAfterAsync([FromRoute] Guid account, [FromRoute] Guid? after = null) =>
        ReadCandidatesAsync(account, after);

    /// <summary>The first page; a cursor in the query binds as it did, and the proof then refuses the query.</summary>
    [HttpGet("{order:guid}/shops")]
    public Task<IResult> ShopsAsync([FromRoute] Guid account, [FromRoute] Guid order, [FromQuery] Guid? after = null) =>
        ReadShopsAsync(account, order, after);

    [HttpGet("{order:guid}/shops/after/{after:guid}")]
    public Task<IResult> ShopsAfterAsync([FromRoute] Guid account, [FromRoute] Guid order, [FromRoute] Guid? after = null) =>
        ReadShopsAsync(account, order, after);

    private async Task<IResult> ReadCandidatesAsync(Guid account, Guid? after) =>
        ReadProof(account, CheckoutOrdersV1.Candidates, CheckoutOrdersV1.CandidatesPath(account, after)) is { } proof
            ? MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CheckoutShopPageV1>>(

                new ReadCheckoutShopsQuery(proof, account, null, after),
                HttpContext.RequestAborted))
            : MerchantDelegationRequest.Invalid(HttpContext);

    private async Task<IResult> ReadShopsAsync(Guid account, Guid order, Guid? after) =>
        ReadProof(account, CheckoutOrdersV1.Shops, CheckoutOrdersV1.ShopsPath(account, order, after)) is { } proof
            ? MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CheckoutShopPageV1>>(

                new ReadCheckoutShopsQuery(proof, account, order, after),
                HttpContext.RequestAborted))
            : MerchantDelegationRequest.Invalid(HttpContext);

    private VerifiedBillingDelegation? ReadProof(Guid account, string action, string path) =>
        MerchantDelegationRequest.ReadGetProof(HttpContext, account, action, path);

    private VerifiedBillingDelegation? PostProof(Guid account, string action, string path) =>
        MerchantDelegationRequest.Bind(HttpContext, account, action, HttpMethods.Post, path);


}
