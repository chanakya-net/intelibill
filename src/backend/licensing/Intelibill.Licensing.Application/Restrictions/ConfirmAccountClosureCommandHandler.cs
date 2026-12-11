using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// Closes the account's proposed scope, unchanged, once the merchant API confirms the owners' consent; a saved operation
/// replays.
/// </summary>
public sealed class ConfirmAccountClosureCommandHandler(IBillingDelegationAccess access, IClosureStore store, ApplicationClock clock,
    ClosureMerchantConsent merchantConsent)
{
    public Task<ErrorOr<ClosureSavedV1>> Handle(ConfirmAccountClosureCommand message, CancellationToken ct)
    {
        var (proof, account, proposalId, input) = message;
        return access.ExecuteAsync<ClosureSavedV1>(proof, async (scope, token) =>
        {
            if (!input.Confirmed || input.OperationKey == Guid.Empty || !ShopClosuresV1.IsDigest(input.ScopeDigest))
            {
                return Errors.Closure.ScopeConfirmationRequired;
            }

            var revision = await store.BillingOwnerRevisionAsync(account, scope.ActorId, token);
            if (revision is null)
            {
                return Errors.Billing.AccountAccessDenied;
            }

            var digest = ShopClosureDigests.Digest(new { proposalId, input });
            var saved = await store.ReadOperationAsync(account, input.OperationKey, token);
            if (saved is not null)
            {
                return saved.ActorId == scope.ActorId && saved.ShopId is null && saved.RequestDigest == digest
                    ? await store.ReadSavedAsync(saved, token) : Errors.Closure.ReviewChanged;
            }

            var proposal = await store.ProposalAsync(account, proposalId, clock.Time.GetUtcNow(), token);
            if (proposal is null || proposal.ActorId != scope.ActorId || proposal.BillingRevision != revision ||
                proposal.ScopeDigest != input.ScopeDigest)
            {
                return Errors.Closure.ReviewChanged;
            }

            if (clock.Time.GetUtcNow() >= proposal.ExpiresAt || await store.AccountClosedAsync(account, token) ||
                !(await store.TargetsAsync(account, null, token)).SequenceEqual(proposal.Targets))
            {
                return Errors.Closure.ReviewChanged;
            }

            var deadline = proposal.ExpiresAt < proof.ExpiresAt ? proposal.ExpiresAt : proof.ExpiresAt;
            var validation = await merchantConsent.RequireConsentAsync(
                (account, proposalId),
                proposal.Targets,
                null,
                false,
                deadline,
                token);
            if (validation.IsError)
            {
                return validation.Errors;
            }

            return await store.SaveAsync(new(Guid.NewGuid(), account, scope.ActorId, null, input.OperationKey,
                digest, EntitlementSnapshotsV1.Instant(clock.Time)), proposal.Targets, validation.Value, token);
        }, ct);
    }
}
