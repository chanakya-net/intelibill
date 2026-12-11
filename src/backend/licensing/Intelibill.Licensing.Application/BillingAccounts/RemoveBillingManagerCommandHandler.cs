using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

public sealed class RemoveBillingManagerCommandHandler(IBillingDelegationAccess access, IBillingMemberRemovalStore store)
{
    public Task<ErrorOr<BillingManagerRemovalV1>> Handle(RemoveBillingManagerCommand message, CancellationToken ct)
    {
        var (delegation, memberId, request) = message;
        var reason = request.Reason?.Trim();
        if (memberId == Guid.Empty || request.OperationKey == Guid.Empty || request.ExpectedVersion < 1
            || reason is not { Length: > 0 and <= BillingInvitationsV1.MaximumRemovalReasonLength }
            || reason.Any(char.IsControl))
        {
            return Task.FromResult<ErrorOr<BillingManagerRemovalV1>>(Errors.Billing.MemberRemovalInvalid);
        }

        return access.ExecuteAsync(delegation, (scope, token) => store.RemoveAsync(new(
            delegation.AccountId!.Value, scope.ActorId, memberId, request.OperationKey, request.ExpectedVersion,
            reason, delegation.RequestId, delegation.ExpiresAt), token), ct);
    }
}

public interface IBillingMemberRemovalStore
{
    Task<ErrorOr<BillingManagerRemovalV1>> RemoveAsync(BillingMemberRemoval command, CancellationToken ct);
}

public sealed record BillingMemberRemoval(Guid AccountId, Guid ActorId, Guid MemberId, Guid OperationKey,
    int ExpectedVersion, string Reason, Guid RequestId, DateTimeOffset ExpiresAt)
{
    public override string ToString() => "[REDACTED]";
}
