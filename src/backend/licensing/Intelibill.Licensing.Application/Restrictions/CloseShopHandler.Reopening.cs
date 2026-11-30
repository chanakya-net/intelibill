using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

public sealed record StoredOwnerConsent(Guid ActorId, string Reference, string DisplayName, DateTimeOffset ConsentedAt,
    Guid MembershipId, long OwnerVersion)
{
    public ReopeningConsentV1 ToContract() => new(Reference, DisplayName, ConsentedAt);
}

public sealed partial class CloseShopHandler
{
    public Task<ErrorOr<ReopeningChoiceV1[]>> ReopeningTargetsAsync(VerifiedBillingDelegation proof, Guid shop,
        ReopeningOwnerRequestV1 request, CancellationToken ct) =>
        access.ExecuteAsync<ReopeningChoiceV1[]>(proof, async (scope, token) =>
        {
            await scope.UseAccountAsync(request.AccountId, token);
            return await store.OpenReopeningsAsync(request.AccountId, shop, request.AffiliationId, token);
        }, ct);

    public Task<ErrorOr<ReopeningConsentV1>> RecordReopeningConsentAsync(VerifiedBillingDelegation proof, Guid shop,
        Guid closure, ReopeningOwnerRequestV1 request, CancellationToken ct) =>
        access.ExecuteAsync<ReopeningConsentV1>(proof, async (scope, token) =>
        {
            if (request.Owner is not { Version: >= 0 } owner || owner.MembershipId == Guid.Empty ||
                request.Input is not { Confirmed: true } input || input.OperationKey == Guid.Empty ||
                MerchantBillingDelegationV1.NormalizeAccountName(input.DisplayName) is not { } name)
                return ReopeningErrors.Invalid;
            await scope.UseAccountAsync(request.AccountId, token);
            await store.LockAccountAsync(request.AccountId, token);
            var target = await store.ReadReopeningTargetAsync(request.AccountId, closure, shop, token);
            if (target is null || target.Reopened || target.AffiliationRequestId != request.AffiliationId)
                return ReopeningErrors.Missing;
            if (await store.OwnerConsentAsync(request.AccountId, closure, shop, scope.ActorId, owner, token) is { } prior)
                return prior.DisplayName == name ? prior.ToContract() : ReopeningErrors.Conflict;
            var now = EntitlementSnapshotsV1.Instant(clock);
            if (now <= target.ClosedAt)
                return ReopeningErrors.Consent;
            return await store.SaveOwnerConsentAsync(request.AccountId, target, scope.ActorId, name, owner, input.OperationKey, now, token);
        }, ct);
}
