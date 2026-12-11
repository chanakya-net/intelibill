using System.Text.Json.Serialization;
using Intelibill.Application.Common.Licensing;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Features.Billing;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Api.Controllers;

public sealed partial class BillingController
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record MemberLookupRequest(string? RecipientKind, string? Recipient)
    {
        public override string ToString() => "[REDACTED]";
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on invitations.
    [HttpPost("{accountId:guid}/members/me/name")]
    [RequestSizeLimit(BillingInvitationsV1.MaximumRequestBytes)]
    [RateLimit(Limit = 30, PeriodInMinutes = 15, BackoffMinutes = 5, FailClosed = true)]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> EditMemberName(Guid accountId, [FromBody] EditBillingMemberNameV1 request,
        [FromServices] IMerchantBillingInvitations invitations, CancellationToken cancellationToken)
    {
        if (ReadCaller() is not { } caller)
        {
            return SessionInvalid();
        }

        var result = await invitations.EditOwnMemberNameAsync(caller, accountId, request, cancellationToken);
        return result.IsError ? Failure(result.FirstError) : Ok(result.Value);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on invitations and request.
    [HttpPost("{accountId:guid}/members/lookup")]
    [RequestSizeLimit(BillingInvitationsV1.MaximumRequestBytes)]
    [RateLimit(Limit = 20, PeriodInMinutes = 60, BackoffMinutes = 15, FailClosed = true)]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> LookupMember(Guid accountId, [FromBody] MemberLookupRequest request,
        [FromServices] IMerchantBillingInvitations invitations, CancellationToken cancellationToken)
    {
        if (ReadCaller() is not { } caller)
        {
            return SessionInvalid();
        }

        var result = await invitations.LookupMemberAsync(
            caller,
            accountId,
            new(request.RecipientKind, request.Recipient),
            cancellationToken);
        return result.IsError ? Failure(result.FirstError) : Ok(result.Value);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on invitations.
    [HttpPost("{accountId:guid}/members/{memberId:guid}/remove")]
    [RequestSizeLimit(BillingInvitationsV1.MaximumRemovalBodyBytes)]
    [RateLimit(Limit = 20, PeriodInMinutes = 60, BackoffMinutes = 15, FailClosed = true)]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> RemoveManager(Guid accountId, Guid memberId,
        [FromBody] RemoveBillingManagerV1 request, [FromServices] IMerchantBillingInvitations invitations,
        CancellationToken cancellationToken)
    {
        if (ReadCaller() is not { } caller)
        {
            return SessionInvalid();
        }

        var result = await invitations.RemoveManagerAsync(caller, accountId, memberId, request, cancellationToken);
        return result.IsError ? Failure(result.FirstError) : Ok(result.Value);
    }
#pragma warning restore CA1062
}
