using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;

namespace Intelibill.Licensing.Api.Billing;

internal static class BillingMemberEndpoints
{
    internal static void MapBillingMembers(this WebApplication app, AuthorizationPolicy policy)
    {
        var path = BillingInvitationsV1.AccountRoute + "/members";
        app.MapPost(path + "/{memberId:guid}/remove", RemoveAsync).RequireAuthorization(policy);
        app.MapPost(path + "/me/name", EditNameAsync).RequireAuthorization(policy);
        app.MapPost(path + "/lookup", LookupAsync).RequireAuthorization(policy);
    }

    private static async Task<IResult> EditNameAsync(HttpContext context, Guid accountId,
        BillingInvitationHandlers handler, CancellationToken ct)
    {
        var assertion = context.Features.Get<VerifiedBillingDelegation>();
        if (assertion is null || assertion.AccountId != accountId ||
            !MerchantDelegationRequest.MatchesBinding(context.Request, assertion, BillingInvitationsV1.EditMemberName,
                HttpMethods.Post, BillingInvitationsV1.MemberName(accountId)) ||
            await MerchantDelegationRequest.ReadBoundBodyAsync<EditBillingMemberNameV1>(context.Request, assertion,
                BillingInvitationsV1.MaximumRequestBytes, ct) is not { } body)
            return CustomerBillingEndpoints.Problem(context, StatusCodes.Status401Unauthorized, BillingDelegationErrors.Invalid);

        var result = await handler.EditNameAsync(assertion, body, ct);
        return result.IsError ? CustomerBillingEndpoints.Failure(context, result.FirstError) : Results.Ok(result.Value);
    }

    private static async Task<IResult> LookupAsync(HttpContext context, Guid accountId,
        BillingInvitationHandlers handler, CancellationToken ct)
    {
        var assertion = context.Features.Get<VerifiedBillingDelegation>();
        if (assertion is null || assertion.AccountId != accountId ||
            !MerchantDelegationRequest.MatchesBinding(context.Request, assertion, BillingInvitationsV1.LookupMember,
                HttpMethods.Post, BillingInvitationsV1.MemberLookup(accountId)) ||
            await MerchantDelegationRequest.ReadBoundBodyAsync<LookupBillingMemberV1>(context.Request, assertion,
                BillingInvitationsV1.MaximumRequestBytes, ct) is not { } body)
            return CustomerBillingEndpoints.Problem(context, StatusCodes.Status401Unauthorized, BillingDelegationErrors.Invalid);

        var result = await handler.LookupAsync(assertion, body, ct);
        return result.IsError ? CustomerBillingEndpoints.Failure(context, result.FirstError) : Results.Ok(result.Value);
    }

    private static async Task<IResult> RemoveAsync(HttpContext context, Guid accountId, Guid memberId,
        RemoveBillingManagerHandler handler, CancellationToken ct)
    {
        var assertion = context.Features.Get<VerifiedBillingDelegation>();
        var path = BillingInvitationsV1.MemberRemoval(accountId, memberId);
        if (assertion is null || assertion.AccountId != accountId ||
            !MerchantDelegationRequest.MatchesBinding(context.Request, assertion, BillingInvitationsV1.RemoveMember,
                HttpMethods.Post, path) ||
            await MerchantDelegationRequest.ReadBoundBodyAsync<RemoveBillingManagerV1>(context.Request, assertion,
                BillingInvitationsV1.MaximumRemovalBodyBytes, ct) is not { } body)
            return CustomerBillingEndpoints.Problem(context, StatusCodes.Status401Unauthorized, BillingDelegationErrors.Invalid);

        var result = await handler.HandleAsync(assertion, memberId, body, ct);
        return result.IsError ? CustomerBillingEndpoints.Failure(context, result.FirstError) : Results.Ok(result.Value);
    }
}
