using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Catalogue;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Changes;

public sealed record ReductionPreviewCreation(CapacityReductionPreviewV1 Preview, bool Created);

/// <summary>Freezes a renewal capacity reduction preview with live merchant counts under the owner's delegation.</summary>
public sealed class PreviewCapacityReductionCommandHandler(IBillingDelegationAccess access, IScheduledCapacityReductionStore store,
    ICapacityChangeQuoteStore quotes, IPublishedCatalogueReader catalogue, ICataloguePublicationApproval approval,
    IMerchantReductionObserver observer, CheckoutClock clock)
{
    public Task<ErrorOr<ReductionPreviewCreation>> Handle(PreviewCapacityReductionCommand message, CancellationToken ct)
    {
        var (proof, account, term, request) = message;
        return access.ExecuteAsync<ReductionPreviewCreation>(proof, async (_, token) =>
        {
            if (!request.IsValid())
            {
                return Errors.Billing.CapacityReductionInvalid;
            }

            var hash = CapacityReductionsV1.PreviewCreateHash(term, request);
            if (await store.FindPreviewByOperationAsync(account, request.OperationKey, token) is { } prior)
            {
                return prior.ActorId == proof.ActorId && prior.RequestHash == hash && prior.Preview.TermId == term
                    ? new ReductionPreviewCreation(prior.Preview, false) : Errors.Billing.OperationPayloadMismatch;
            }

            var now = BillingAccountRules.StorageInstant(clock.Time.GetUtcNow());
            var source = await quotes.SourceAsync(account, term, now, token);
            if (ScheduledChangeValidator.ValidateSource(source, now, request.ObservedCapacity,
                request.ObservedMemberAllowance, request.ObservedPaidThrough) is { } sourceError)
            {
                return sourceError;
            }

            var offer = await TargetOfferAsync(proof, request.TargetPlanVersionId, token);
            var target = ScheduledChangeValidator.ValidateTarget(source!, offer, request.TargetCapacity);
            if (target.IsError)
            {
                return target.Errors;
            }

            var observed = await observer.ObserveAsync(account, term, source!.Shops, token);
            if (observed.IsError)
            {
                return observed.Errors;
            }

            if (!MatchesSourceAffiliations(source, observed.Value))
            {
                return Errors.Billing.CapacityReductionSourceChanged;
            }

            var preview = BuildPreview(account, source, target.Value, observed.Value, now);
            if (!CapacityReductionEvidence.PreviewIsComplete(preview, source) || !await store.SavePreviewAsync(preview, source,
                    observed.Value, (proof.ActorId, request.OperationKey, hash, proof.ReplayId), token))
            {
                return Errors.Billing.CapacityReductionSourceChanged;
            }

            return new ReductionPreviewCreation(preview, true);
        }, ct);
    }

    private async Task<PublishedPlanTermsV1?> TargetOfferAsync(VerifiedBillingDelegation proof, Guid version, CancellationToken ct) =>
        approval.PublicFixtureFilter is { } filter &&
        await catalogue.ReadVersionAsync(proof.ReplayId, version, filter, true, ct) is
        { AvailableForNewPurchase: true, Terms: { Kind: "single-shop" or "multi-shop" } offer }
            ? offer : null;

    private static bool MatchesSourceAffiliations(CapacityChangeSource source,
        IReadOnlyDictionary<Guid, ReductionObservedShopV1> observed) =>
        observed.Count == source.Shops.Length &&
        source.Shops.All(shop => observed.TryGetValue(shop.ShopId, out var seen) &&
            seen.AffiliationMatched && seen.AffiliationRequestId == shop.RequestId);

    private static CapacityReductionPreviewV1 BuildPreview(Guid account, CapacityChangeSource source,
        ReductionTargetTerms target, IReadOnlyDictionary<Guid, ReductionObservedShopV1> observed, DateTimeOffset now)
    {
        var offer = target.Offer;
        var conflicted = source.Shops.Count(s => observed[s.ShopId].ActiveMembers > offer.MembersPerShop);
        var digest = ReductionTransportV1.ObservationDigest(source.Shops.Select(s =>
            (s.ShopId, s.RequestId, observed[s.ShopId].ActiveMembers, observed[s.ShopId].SeatHash)));
        var preview = new CapacityReductionPreviewV1(account, Guid.NewGuid(), source.TermId, source.PlanVersionId,
            offer.PlanId, offer.VersionId, offer.VersionNumber, offer.Name, target.Period, source.Capacity,
            target.TargetCapacity, source.MemberAllowance!.Value, offer.MembersPerShop, target.TargetMode,
            source.Capacity - target.TargetCapacity, Math.Max(0, source.Capacity - source.Shops.Length),
            Math.Max(0, source.Shops.Length - target.TargetCapacity), source.Shops.Length,
            CheckoutOrdersV1.ShopHash(source.Shops.Select(s => s.ShopId)), source.Hash(), digest,
            conflicted > 0, conflicted, target.AmountPaise, offer.Currency, offer.PriceBasis,
            offer.CustomerTermsVersion, offer.RefundPolicyVersion, BillingCalendar.Zone, BillingCalendar.Version,
            RenewalPolicy.Version, ScheduledChangeValidator.AnchorText(target.Anchor), target.NextOrdinal,
            source.StartsAt, source.EndsAt, target.NextStartsAt, target.NextEndsAt, source.Suspended,
            now, now + CheckoutQuotePolicy.Lifetime, offer.DevelopmentFixture, string.Empty);
        return preview with { SnapshotHash = CapacityReductionsV1.PreviewSnapshotHash(preview) };
    }
}
