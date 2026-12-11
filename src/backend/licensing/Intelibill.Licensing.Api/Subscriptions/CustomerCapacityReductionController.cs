using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Changes;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Subscriptions;

/// <summary>
/// Owner-selected capacity reductions at renewal (CapacityReduction), delegated by the merchant API: the preview and its
/// shops, the schedule, its read, recovery and shops, its order and its resolution. The verified delegation must name
/// the account and bind each request's action, method and path; a write reads the exact bounded body the digest names.
/// Answers are written with <c>Results.Ok</c>, and a new schedule with <c>Results.Created</c>, as before.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}/subscriptions/{term:guid}/capacity-reductions")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerCapacityReductionController(IMessageBus bus) : ControllerBase
{
    [HttpPost("previews")]
    public async Task<IResult> PreviewAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            CapacityReductionsV1.Preview,
            HttpMethods.Post,
            CapacityReductionsV1.PreviewsPath(account, term));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<CreateCapacityReductionPreviewV1>(

            Request,
            proof,
            CapacityReductionsV1.MaxPreviewCreateBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new PreviewCapacityReductionCommand(proof, account, term, request);
        var result = await bus.InvokeAsync<ErrorOr<ReductionPreviewCreation>>(command, ct);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value.Preview);
    }

    /// <summary>The first page; a cursor in the query binds as it did, and the proof then refuses the query.</summary>
    [HttpGet("previews/{preview:guid}/shops")]
    public Task<IResult> ReadPreviewShopsAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid preview,
        [FromQuery] Guid? after = null) =>
        ReadPreviewShopPageAsync(account, term, preview, after);

    [HttpGet("previews/{preview:guid}/shops/after/{after:guid}")]
    public Task<IResult> ReadPreviewShopsAfterAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid preview,
        [FromRoute] Guid? after) =>
        ReadPreviewShopPageAsync(account, term, preview, after);

    [HttpPost]
    public async Task<IResult> ScheduleAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            CapacityReductionsV1.Schedule,
            HttpMethods.Post,
            CapacityReductionsV1.BasePath(account, term));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<ScheduleCapacityReductionV1>(

            Request,
            proof,
            CapacityReductionsV1.MaxScheduleBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new ScheduleCapacityReductionCommand(proof, account, term, request);
        var result = await bus.InvokeAsync<ErrorOr<ReductionScheduleCreation>>(command, ct);
        if (result.IsError)
        {
            return LicensingProblems.MerchantFailure(HttpContext, result.FirstError);
        }

        var schedule = result.Value.Schedule;
        return result.Value.Created
            ? Results.Created(
                CapacityReductionsV1.DetailPath(account, term, schedule.ScheduleId),
                schedule)
            : Results.Ok(schedule);
    }

    [HttpGet]
    public async Task<IResult> ReadAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(
            HttpContext,
            account,
            CapacityReductionsV1.Read,
            CapacityReductionsV1.BasePath(account, term));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<ScheduledCapacityReductionV1>>(

                new ReadCapacityReductionQuery(proof, account, term),
                HttpContext.RequestAborted));
    }

    [HttpGet("operations/{key:guid}")]
    public async Task<IResult> RecoverAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid key)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(
            HttpContext,
            account,
            CapacityReductionsV1.Recover,
            CapacityReductionsV1.RecoverPath(account, term, key));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<ScheduledCapacityReductionV1>>(

                new RecoverCapacityReductionQuery(proof, account, term, key),
                HttpContext.RequestAborted));
    }

    /// <summary>The first page; a cursor in the query binds as it did, and the proof then refuses the query.</summary>
    [HttpGet("{schedule:guid}/shops")]
    public Task<IResult> ReadShopsAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid schedule,
        [FromQuery] Guid? after = null) =>
        ReadShopPageAsync(account, term, schedule, after);

    [HttpGet("{schedule:guid}/shops/after/{after:guid}")]
    public Task<IResult> ReadShopsAfterAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid schedule,
        [FromRoute] Guid? after) =>
        ReadShopPageAsync(account, term, schedule, after);

    [HttpPost("{schedule:guid}/order")]
    public async Task<IResult> OrderAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid schedule)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            CheckoutOrdersV1.Create,
            HttpMethods.Post,
            CapacityReductionsV1.OrderPath(account, term, schedule));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<CreateReductionOrderV1>(

            Request,
            proof,
            CapacityReductionsV1.MaxOrderBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new CreateCapacityReductionOrderCommand(proof, account, term, schedule, request);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<CheckoutQuoteV1>>(command, ct));
    }

    [HttpPost("{schedule:guid}/resolve")]
    public async Task<IResult> ResolveAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid schedule)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            CapacityReductionsV1.Resolve,
            HttpMethods.Post,
            CapacityReductionsV1.ResolvePath(account, term, schedule));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<ResolveCapacityReductionV1>(

            Request,
            proof,
            CapacityReductionsV1.MaxResolveBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new ResolveCapacityReductionCommand(proof, account, term, schedule, request);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<ScheduledCapacityReductionV1>>(command, ct));
    }

    private async Task<IResult> ReadPreviewShopPageAsync(
        Guid account,
        Guid term,
        Guid preview,
        Guid? after)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(
            HttpContext,
            account,
            CapacityReductionsV1.PreviewShops,
            CapacityReductionsV1.PreviewShopsPath(account, term, preview, after));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CapacityReductionShopPageV1>>(

                new ReadCapacityReductionPreviewShopsQuery(proof, account, term, preview, after),
                HttpContext.RequestAborted));
    }

    private async Task<IResult> ReadShopPageAsync(
        Guid account,
        Guid term,
        Guid schedule,
        Guid? after)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(
            HttpContext,
            account,
            CapacityReductionsV1.Shops,
            CapacityReductionsV1.ShopsPath(account, term, schedule, after));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CapacityReductionShopPageV1>>(

                new ReadCapacityReductionShopsQuery(proof, account, term, schedule, after),
                HttpContext.RequestAborted));
    }

}
