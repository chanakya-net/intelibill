using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

public sealed partial class CloseShopHandler(IBillingDelegationAccess access, IClosureStore store, TimeProvider clock,
    ClosureMerchantConsent merchantConsent, ClosureProposalViews views)
{
    public Task<ErrorOr<ClosureSavedV1>> CloseAsync(VerifiedBillingDelegation proof, Guid shop,
        ShopClosureRequestV1 input, CancellationToken ct) => access.ExecuteAsync<ClosureSavedV1>(proof, async (scope, token) =>
    {
        if (input.AccountId == Guid.Empty || input.Target?.ShopId != shop || input.OperationKey == Guid.Empty ||
            !ShopClosuresV1.IsDigest(input.WorkDigest))
            return Stale;

        await scope.UseAccountAsync(input.AccountId, token);
        await store.LockAccountAsync(input.AccountId, token);
        if (clock.GetUtcNow() >= proof.ExpiresAt) return BillingDelegationErrors.Invalid;

        var targets = await store.TargetsAsync(input.AccountId, shop, token);
        if (targets is not [var actual] || actual.AffiliationRequestId != input.Target.AffiliationRequestId)
            return Stale;
        var digest = ShopClosureDigests.Digest(input);
        var saved = await store.ReadOperationAsync(input.AccountId, input.OperationKey, token);
        if (saved is not null && (saved.ActorId != scope.ActorId || saved.ShopId != shop || saved.RequestDigest != digest))
            return Stale;
        if (saved is null && (actual.ClosureVersion != input.Target.ClosureVersion ||
            await store.ClosedAtAsync(input.AccountId, shop, token) is not null))
            return Stale;

        var validation = await merchantConsent.RequireConsentAsync(input.AccountId, input.OperationKey, [input.Target], scope.ActorId,
            saved is not null, proof.ExpiresAt, token);
        if (validation.IsError) return validation.Errors;
        if (validation.Value.Targets is not [var consent] || consent.WorkDigest != input.WorkDigest)
            return Stale;
        return saved is not null ? await store.ReadSavedAsync(saved, token) :
            await store.SaveAsync(new(Guid.NewGuid(), input.AccountId, scope.ActorId, shop, input.OperationKey,
                digest, EntitlementSnapshotsV1.Instant(clock)), [input.Target], validation.Value, token);
    }, ct);

    private static Error Stale => ShopClosureErrors.Stale;
}
