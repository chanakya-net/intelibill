using System.Net;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Features.Billing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Infrastructure.Billing;

internal sealed partial class MerchantBillingClient
{
    public Task<ErrorOr<BillingManagerRemovalV1>> RemoveManagerAsync(MerchantBillingCaller caller, Guid accountId,
        Guid memberId, RemoveBillingManagerV1 request, CancellationToken cancellationToken)
    {
        var reason = request.Reason?.Trim();
        if (memberId == Guid.Empty || request.OperationKey == Guid.Empty || request.ExpectedVersion < 1 ||
            reason is not { Length: > 0 and <= BillingInvitationsV1.MaximumRemovalReasonLength } || reason.Any(char.IsControl))
        {
            return Task.FromResult<ErrorOr<BillingManagerRemovalV1>>(InvalidRemoval());
        }

        var body = JsonSerializer.SerializeToUtf8Bytes(request with { Reason = reason }, Json);
        return ReadInvitationAsync<BillingManagerRemovalV1>(caller,
            new(BillingInvitationsV1.RemoveMember, HttpMethod.Post, BillingInvitationsV1.MemberRemoval(accountId, memberId),
                accountId, body),
            result => result.AccountId == accountId && result.MemberId == memberId &&
                result.OperationKey == request.OperationKey && result.Revision == (long)request.ExpectedVersion + 1 &&
                result.Status == "Removed" && result.RemovedAt != default, cancellationToken);
    }

    public Task<ErrorOr<BillingMemberV1>> EditOwnMemberNameAsync(MerchantBillingCaller caller, Guid accountId,
        EditBillingMemberNameV1 request, CancellationToken ct)
    {
        if (!BillingInvitationsV1.TryNormalizeDisplayName(request.DisplayName, out var name))
        {
            return Task.FromResult<ErrorOr<BillingMemberV1>>(Errors.Billing.MemberDisplayNameInvalid);
        }

        var body = JsonSerializer.SerializeToUtf8Bytes(request with { DisplayName = name }, Json);
        return ReadInvitationAsync<BillingMemberV1>(caller,
            new(BillingInvitationsV1.EditMemberName, HttpMethod.Post, BillingInvitationsV1.MemberName(accountId), accountId, body),
            result => IsValidMember(result) && result.IsCurrent && result.DisplayName == name, ct);
    }

    public async Task<ErrorOr<BillingMemberLookupV1>> LookupMemberAsync(MerchantBillingCaller caller, Guid accountId,
        MerchantBillingMemberLookup request, CancellationToken ct)
    {
        if (NormalizeRecipient(request.RecipientKind, request.Recipient) is not { } recipient)
        {
            return MerchantBillingInvitationErrors.InvalidRecipient;
        }

        var owner = await ReadInvitationAsync<BillingOwnerRevisionV1>(caller,
            new(
                BillingInvitationsV1.OwnerCheck,
                HttpMethod.Get,
                BillingInvitationsV1.AccountInvitations(accountId) + "/owner",
                accountId,
                []),
            result => result.OwnerRevision > 0, ct);
        if (owner.IsError)
        {
            return owner.Errors;
        }

        var actor = await ResolveVerifiedRecipientAsync(request.RecipientKind, recipient, ct);
        if (actor.IsError)
        {
            return actor.Errors;
        }

        var body = JsonSerializer.SerializeToUtf8Bytes(new LookupBillingMemberV1(actor.Value), Json);
        return await ReadInvitationAsync<BillingMemberLookupV1>(caller,
            new(BillingInvitationsV1.LookupMember, HttpMethod.Post, BillingInvitationsV1.MemberLookup(accountId), accountId, body),
            result => result.Member is null ||
                IsValidMember(result.Member) && result.Member.Role == MerchantBillingDelegationV1.ManagerRole &&
                !result.Member.IsCurrent && actor.Value is not null, ct);
    }

    private static bool IsValidMember(BillingMemberV1 item) =>
        item is { Revision: > 0, Role: MerchantBillingDelegationV1.OwnerRole or MerchantBillingDelegationV1.ManagerRole } &&
        item.MemberId != Guid.Empty && BusinessReferences.IsValid(item.Reference, "MEM") &&
        BillingInvitationsV1.TryNormalizeDisplayName(item.DisplayName, out var name) && name == item.DisplayName;

    private Error MapRemovalFailure(HttpStatusCode status, string? code) => (status, code) switch
    {
        (HttpStatusCode.BadRequest, "Billing.MemberRemovalInvalid") => InvalidRemoval(),
        (HttpStatusCode.NotFound, "Billing.MemberUnavailable") =>
            Error.NotFound(code, "This billing member is unavailable."),
        (HttpStatusCode.Conflict, "Billing.MemberVersionConflict") =>
            Error.Conflict(code, "Billing membership changed. Reload and try again."),
        (HttpStatusCode.Conflict, "Billing.OwnerRemovalForbidden") =>
            Error.Conflict(code, "The Billing Owner cannot be removed."),
        (HttpStatusCode.Conflict, "Billing.OperationPayloadMismatch") => MerchantBillingErrors.PayloadMismatch,
        _ => Unavailable("UpstreamStatus"),
    };

    private static Error InvalidRemoval() => Errors.Billing.MemberRemovalInvalid;
}
