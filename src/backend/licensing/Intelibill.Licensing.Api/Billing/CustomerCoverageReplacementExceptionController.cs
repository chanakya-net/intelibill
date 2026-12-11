using ErrorOr;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// Early coverage replacement exceptions, delegated by the merchant API. The verified delegation must bind each
/// request's action, method and path, and name the account except for the outgoing shop owner's read; a read carries
/// no body, a request the exact bounded body the digest names.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerCoverageReplacementExceptionController(IMessageBus bus) : ControllerBase
{
    private const string Exceptions = "subscriptions/{term:guid}/coverage-replacement-exceptions";

    [HttpGet("coverage-replacement-exceptions/{shop:guid}/{exceptionId:guid}/owner")]
    public async Task<IResult> ReadForOwnerAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid shop,
        [FromRoute] Guid exceptionId)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            null,
            CoverageReplacementExceptionsV1.OwnerRead,
            HttpMethods.Get,
            CoverageReplacementExceptionsV1.OwnerPath(account, shop, exceptionId));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageReplacementExceptionV1>>(

                new ReadCoverageReplacementExceptionForOwnerQuery(proof, account, shop, exceptionId),
                HttpContext.RequestAborted));
    }

    [HttpPost(Exceptions)]
    public async Task<IResult> RequestAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            CoverageReplacementExceptionsV1.Request,
            HttpMethods.Post,
            CoverageReplacementExceptionsV1.Path(account, term));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<RequestCoverageReplacementExceptionV1>(

            Request,
            proof,
            CoverageReplacementExceptionsV1.MaxRequestBytes,
            ct) is not { } body)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new RequestCoverageReplacementExceptionCommand(proof, account, term, body);
        return MerchantDelegationRequest.Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<CoverageReplacementExceptionV1>>(command, ct));
    }

    [HttpGet(Exceptions + "/operations/{key:guid}")]
    public async Task<IResult> RecoverAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid key)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            account,
            CoverageReplacementExceptionsV1.Recover,
            HttpMethods.Get,
            CoverageReplacementExceptionsV1.RecoverPath(account, term, key));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageReplacementExceptionV1>>(

                new RecoverCoverageReplacementExceptionQuery(proof, account, term, key),
                HttpContext.RequestAborted));
    }

    /// <summary>The first page; a page number in the query binds as it did, and the proof then refuses the query.</summary>
    [HttpGet(Exceptions)]
    public Task<IResult> ReadAsync([FromRoute] Guid account, [FromRoute] Guid term, [FromQuery] int page = 1) =>
        ReadExceptionsAsync(account, term, page);

    [HttpGet(Exceptions + "/pages/{page:int}")]
    public Task<IResult> ReadPageAsync([FromRoute] Guid account, [FromRoute] Guid term, [FromRoute] int page) =>
        ReadExceptionsAsync(account, term, page);

    private async Task<IResult> ReadExceptionsAsync(
        Guid account,
        Guid term,
        int page)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            account,
            CoverageReplacementExceptionsV1.Read,
            HttpMethods.Get,
            CoverageReplacementExceptionsV1.ReadPath(account, term, page));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageReplacementExceptionPreviewV1>>(

                    new ReadCoverageReplacementExceptionsQuery(proof, account, term, page),
                    HttpContext.RequestAborted));
    }
}
