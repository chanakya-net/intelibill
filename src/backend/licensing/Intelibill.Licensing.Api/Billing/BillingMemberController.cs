using ErrorOr;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// Billing member writes and lookup, delegated by the merchant API. The verified delegation must name the account and
/// bind the action, POST and path, and the request must carry the exact bounded body its digest names.
/// </summary>
[Route(BillingInvitationsV1.AccountRoute + "/members")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class BillingMemberController(IMessageBus bus) : ControllerBase
{
    [HttpPost("{memberId:guid}/remove")]
    public async Task<IResult> RemoveAsync(
        [FromRoute] Guid accountId,
        [FromRoute] Guid memberId)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            accountId,
            BillingInvitationsV1.RemoveMember,
            HttpMethods.Post,
            BillingInvitationsV1.MemberRemoval(accountId, memberId));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<RemoveBillingManagerV1>(
            Request,
            proof,
            BillingInvitationsV1.MaximumRemovalBodyBytes,
            ct) is not { } body)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new RemoveBillingManagerCommand(proof, memberId, body);
        var result = await bus.InvokeAsync<ErrorOr<BillingManagerRemovalV1>>(command, ct);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    [HttpPost("me/name")]
    public async Task<IResult> EditNameAsync([FromRoute] Guid accountId)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            accountId,
            BillingInvitationsV1.EditMemberName,
            HttpMethods.Post,
            BillingInvitationsV1.MemberName(accountId));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<EditBillingMemberNameV1>(
            Request,
            proof,
            BillingInvitationsV1.MaximumRequestBytes,
            ct) is not { } body)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<BillingMemberV1>>(new EditBillingMemberNameCommand(proof, body), ct);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    [HttpPost("lookup")]
    public async Task<IResult> LookupAsync([FromRoute] Guid accountId)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            accountId,
            BillingInvitationsV1.LookupMember,
            HttpMethods.Post,
            BillingInvitationsV1.MemberLookup(accountId));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<LookupBillingMemberV1>(
            Request,
            proof,
            BillingInvitationsV1.MaximumRequestBytes,
            ct) is not { } body)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<BillingMemberLookupV1>>(new LookupBillingMemberQuery(proof, body), ct);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }
}
