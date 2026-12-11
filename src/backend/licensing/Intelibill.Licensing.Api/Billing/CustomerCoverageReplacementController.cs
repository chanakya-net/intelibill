using ErrorOr;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// Coverage replacements, delegated by the merchant API. The verified delegation must bind each request's action,
/// method and path, and name the account except for the incoming shop owner's read; a read carries no body, a
/// schedule the exact bounded body the digest names.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerCoverageReplacementController(IMessageBus bus) : ControllerBase
{
    private const string Replacements = "subscriptions/{term:guid}/coverage-replacements";
    private const int RequestBodyBytes = 1024;

    [HttpGet("coverage-replacements/{shop:guid}/{replacement:guid}/owner")]
    public async Task<IResult> ReadForOwnerAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid shop,
        [FromRoute] Guid replacement)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            null,
            CoverageReplacementsV1.OwnerRead,
            HttpMethods.Get,
            CoverageReplacementsV1.OwnerPath(account, shop, replacement));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageReplacementV1>>(

                new ReadCoverageReplacementForOwnerQuery(proof, account, shop, replacement),
                HttpContext.RequestAborted));
    }

    [HttpPost(Replacements)]
    public async Task<IResult> ScheduleAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            CoverageReplacementsV1.Schedule,
            HttpMethods.Post,
            CoverageReplacementsV1.Path(account, term));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<ScheduleCoverageReplacementV1>(

            Request,
            proof,
            RequestBodyBytes,
            ct) is not { } body)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new ScheduleCoverageReplacementCommand(proof, account, term, body);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<CoverageReplacementV1>>(command, ct));
    }

    [HttpGet(Replacements + "/operations/{key:guid}")]
    public async Task<IResult> RecoverAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid key)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            account,
            CoverageReplacementsV1.Recover,
            HttpMethods.Get,
            $"{CoverageReplacementsV1.Path(account, term)}/operations/{key:D}");
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageReplacementV1>>(

                new RecoverCoverageReplacementQuery(proof, account, term, key),
                HttpContext.RequestAborted));
    }

    /// <summary>The first page; a page number in the query binds as it did, and the proof then refuses the query.</summary>
    [HttpGet(Replacements)]
    public Task<IResult> ReadAsync([FromRoute] Guid account, [FromRoute] Guid term, [FromQuery] int page = 1) =>
        ReadReplacementsAsync(account, term, page);

    [HttpGet(Replacements + "/pages/{page:int}")]
    public Task<IResult> ReadPageAsync([FromRoute] Guid account, [FromRoute] Guid term, [FromRoute] int page) =>
        ReadReplacementsAsync(account, term, page);

    private async Task<IResult> ReadReplacementsAsync(
        Guid account,
        Guid term,
        int page)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            account,
            CoverageReplacementsV1.Read,
            HttpMethods.Get,
            CoverageReplacementsV1.ReadPath(account, term, page));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageReplacementPreviewV1>>(

                new ReadCoverageReplacementsQuery(proof, account, term, page),
                HttpContext.RequestAborted));
    }
}
