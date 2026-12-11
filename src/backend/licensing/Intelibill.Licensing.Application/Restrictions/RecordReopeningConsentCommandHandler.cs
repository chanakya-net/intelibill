using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>Records a shop owner's consent to reopening one closure of the shop, after it closed; the same consent replays.</summary>
public sealed class RecordReopeningConsentCommandHandler(IBillingDelegationAccess access, IClosureStore store, ApplicationClock clock)
{
    public Task<ErrorOr<ReopeningConsentV1>> Handle(RecordReopeningConsentCommand message, CancellationToken ct)
    {
        var (proof, shop, closure, request) = message;
        return access.ExecuteAsync<ReopeningConsentV1>(proof, async (scope, token) =>
        {
            if (request.Owner is not { Version: >= 0 } owner || owner.MembershipId == Guid.Empty ||
                request.Input is not { Confirmed: true } input || input.OperationKey == Guid.Empty ||
                MerchantBillingDelegationV1.NormalizeAccountName(input.DisplayName) is not { } name)
            {
                return Errors.Reopening.Invalid;
            }

            await scope.UseAccountAsync(request.AccountId, token);
            await store.LockAccountAsync(request.AccountId, token);
            var target = await store.ReadReopeningTargetAsync(request.AccountId, closure, shop, token);
            if (target is null || target.Reopened || target.AffiliationRequestId != request.AffiliationId)
            {
                return Errors.Reopening.NotFound;
            }

            if (await store.OwnerConsentAsync(request.AccountId, closure, shop, scope.ActorId, owner, token) is { } prior)
            {
                return prior.DisplayName == name ? prior.ToContract() : Errors.Reopening.VersionConflict;
            }

            var now = EntitlementSnapshotsV1.Instant(clock.Time);
            if (now <= target.ClosedAt)
            {
                return Errors.Reopening.ConsentRequired;
            }

            return await store.SaveOwnerConsentAsync(
                request.AccountId,
                target,
                (scope.ActorId, name, owner),
                input.OperationKey,
                now,
                token);
        }, ct);
    }
}
