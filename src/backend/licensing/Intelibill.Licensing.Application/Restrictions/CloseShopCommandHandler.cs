using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>Closes one shop for its billing owner, once the merchant API confirms the owners' consent; a saved operation replays.</summary>
public sealed class CloseShopCommandHandler(IBillingDelegationAccess access, IClosureStore store, ApplicationClock clock,
    ClosureMerchantConsent merchantConsent)
{
    public Task<ErrorOr<ClosureSavedV1>> Handle(CloseShopCommand message, CancellationToken ct)
    {
        var (proof, shop, input) = message;
        return access.ExecuteAsync<ClosureSavedV1>(proof, async (scope, token) =>
        {
            if (input.AccountId == Guid.Empty || input.Target?.ShopId != shop || input.OperationKey == Guid.Empty ||
                !ShopClosuresV1.IsDigest(input.WorkDigest))
            {
                return Errors.Closure.ReviewChanged;
            }

            await scope.UseAccountAsync(input.AccountId, token);
            await store.LockAccountAsync(input.AccountId, token);
            if (clock.Time.GetUtcNow() >= proof.ExpiresAt)
            {
                return Errors.Billing.DelegationInvalid;
            }

            var targets = await store.TargetsAsync(input.AccountId, shop, token);
            if (targets is not [var actual] || actual.AffiliationRequestId != input.Target.AffiliationRequestId)
            {
                return Errors.Closure.ReviewChanged;
            }

            var digest = ShopClosureDigests.Digest(input);
            var saved = await store.ReadOperationAsync(input.AccountId, input.OperationKey, token);
            if (saved is not null && (saved.ActorId != scope.ActorId || saved.ShopId != shop || saved.RequestDigest != digest))
            {
                return Errors.Closure.ReviewChanged;
            }

            if (saved is null && (actual.ClosureVersion != input.Target.ClosureVersion ||
                await store.ClosedAtAsync(input.AccountId, shop, token) is not null))
            {
                return Errors.Closure.ReviewChanged;
            }

            var validation = await merchantConsent.RequireConsentAsync((input.AccountId, input.OperationKey), [input.Target], scope.ActorId,
                saved is not null, proof.ExpiresAt, token);
            if (validation.IsError)
            {
                return validation.Errors;
            }

            if (validation.Value.Targets is not [var consent] || consent.WorkDigest != input.WorkDigest)
            {
                return Errors.Closure.ReviewChanged;
            }

            return saved is not null ? await store.ReadSavedAsync(saved, token) :
                await store.SaveAsync(new(Guid.NewGuid(), input.AccountId, scope.ActorId, shop, input.OperationKey,
                    digest, EntitlementSnapshotsV1.Instant(clock.Time)), [input.Target], validation.Value, token);
        }, ct);
    }
}
