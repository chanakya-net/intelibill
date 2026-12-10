using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Trials;

/// <summary>
/// Applies a delivered trial consent once, in the delivery transaction: a replay answers its recorded result, a new
/// consent is judged against the shop's affiliation, history, the current policy and the account trial cap.
/// </summary>
public sealed class ApplyShopTrialConsentCommandHandler(ITrialStore store, ITrialPolicyReader policies, TrialDeliveryClock clock)
{
    public Task<ErrorOr<ShopTrialDeliveryResultV1>> Handle(ApplyShopTrialConsentCommand message, CancellationToken ct)
    {
        var (consent, proof) = message;
        return store.InDeliveryAsync(consent, proof, (affiliation, token) =>
            ApplyInScopeAsync(consent, proof, affiliation, token), ct);
    }

    private async Task<ErrorOr<ShopTrialDeliveryResultV1>> ApplyInScopeAsync(ShopTrialConsentV1 consent,
        TrialDeliveryProof proof, TrialAffiliation? affiliation, CancellationToken ct)
    {
        if (await store.ReadReceiptAsync(consent, ct) is { } replay)
        {
            return replay.EventId == consent.EventId && replay.Digest == proof.Digest
                ? new ShopTrialDeliveryResultV1(replay.EventId, replay.Status, replay.Reason)
                : Errors.Trial.PayloadMismatch;
        }

        var policy = await policies.ReadAsync(null, ct);
        var now = SubscriptionStatusProjection.EvaluationInstant(clock.Time);
        var interval = ShopTrialCapacity.Interval(consent.AcceptedAt);
        var reason = TrialEligibilityPolicy.Check(affiliation, await store.HasHistoryAsync(consent.ShopId, ct),
            await store.HasPaidCoverageAsync(consent.ShopId, ct), policy);
        if (reason is null)
        {
            reason = affiliation!.AppliedAt > consent.AcceptedAt ? "AffiliationRequired" :
                TrialEligibilityPolicy.CheckConsent(consent, policy!, interval, now) ??
                await ShopTrialCapacity.ReasonAsync(store, affiliation, policy!, interval, ct);
        }

        var result = new ShopTrialDeliveryResultV1(consent.EventId, reason is null ? "Applied" : "NeedsReview", reason);
        var history = reason is null ? History(consent, affiliation!, policy!, interval, proof.Digest, now) : null;
        await store.SaveAsync(consent, proof, result, affiliation, history, ct);
        return result;
    }

    private static TrialHistory History(ShopTrialConsentV1 consent, TrialAffiliation affiliation, ShopTrialPolicyV1 policy,
        TrialInterval interval, string digest, DateTimeOffset now) =>
        new(consent.ShopId, affiliation.AccountId, Guid.NewGuid(), consent.EventId, consent.Acceptance.OperationKey,
            consent.ActorId, consent.MembershipId, consent.AuthorityVersion, policy.PolicyId, policy.PolicyRevision,
            policy.TermsVersion, policy.MemberCap, policy.AccountTrialCap, consent.ActiveMembers, interval.StartsAt,
            interval.EndsAt, now, digest, policy.DevelopmentFixture);
}
