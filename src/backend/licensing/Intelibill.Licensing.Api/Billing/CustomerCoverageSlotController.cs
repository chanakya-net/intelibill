using ErrorOr;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// Unused coverage slot assignments, delegated by the merchant API. The verified delegation must bind each request's
/// action, method and path, and name the account except for the shop owner's read; a read carries no body, a request
/// the exact bounded body the digest names.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerCoverageSlotController(IMessageBus bus) : ControllerBase
{
    private const string Slots = "subscriptions/{term:guid}/slot-assignments";
    private const int RequestBodyBytes = 1024;

    [HttpPost(Slots)]
    public async Task<IResult> RequestAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            CoverageSlotsV1.Request,
            HttpMethods.Post,
            CoverageSlotsV1.Path(account, term));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<AssignUnusedCoverageSlotV1>(

            Request,
            proof,
            RequestBodyBytes,
            ct) is not { } body)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new AssignCoverageSlotCommand(proof, account, term, body);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<CoverageSlotAssignmentV1>>(command, ct));
    }

    /// <summary>The first page; a page number in the query binds as it did, and the proof then refuses the query.</summary>
    [HttpGet(Slots)]
    public Task<IResult> ReadAsync([FromRoute] Guid account, [FromRoute] Guid term, [FromQuery] int page = 1) =>
        ReadSlotsAsync(account, term, page);

    [HttpGet(Slots + "/pages/{page:int}")]
    public Task<IResult> ReadPageAsync([FromRoute] Guid account, [FromRoute] Guid term, [FromRoute] int page) =>
        ReadSlotsAsync(account, term, page);

    [HttpGet(Slots + "/operations/{key:guid}")]
    public async Task<IResult> RecoverAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid key)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            account,
            CoverageSlotsV1.Recover,
            HttpMethods.Get,
            $"{CoverageSlotsV1.Path(account, term)}/operations/{key:D}");
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageSlotAssignmentV1>>(

                new RecoverCoverageSlotAssignmentQuery(proof, account, term, key),
                HttpContext.RequestAborted));
    }

    [HttpGet("slot-assignments/{shop:guid}/{assignment:guid}/owner")]
    public async Task<IResult> ReadForOwnerAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid shop,
        [FromRoute] Guid assignment)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            null,
            CoverageSlotsV1.OwnerRead,
            HttpMethods.Get,
            CoverageSlotsV1.OwnerPath(account, shop, assignment));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageSlotAssignmentV1>>(

                new ReadCoverageSlotForOwnerQuery(proof, account, shop, assignment),
                HttpContext.RequestAborted));
    }

    private async Task<IResult> ReadSlotsAsync(
        Guid account,
        Guid term,
        int page)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            account,
            CoverageSlotsV1.Read,
            HttpMethods.Get,
            CoverageSlotsV1.ReadPath(account, term, page));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageSlotTermV1>>(

                new ReadCoverageSlotsQuery(proof, account, term, page),
                HttpContext.RequestAborted));
    }
}
