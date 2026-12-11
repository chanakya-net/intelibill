using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Changes;

public sealed record ReductionScheduleCreation(ScheduledCapacityReductionV1 Schedule, bool Created);

/// <summary>Schedules a previewed capacity reduction at renewal, after the owner explicitly confirms the retained shops.</summary>
public sealed class ScheduleCapacityReductionCommandHandler(IBillingDelegationAccess access, IScheduledCapacityReductionStore store,
    ICapacityChangeQuoteStore quotes, ICheckoutOrderStore orders, IMerchantReductionObserver observer, CheckoutClock clock)
{
    public Task<ErrorOr<ReductionScheduleCreation>> Handle(ScheduleCapacityReductionCommand message, CancellationToken ct)
    {
        var (proof, account, term, request) = message;
        return access.ExecuteAsync<ReductionScheduleCreation>(proof, async (_, token) =>
        {
            if (!request.IsValid())
            {
                return Errors.Billing.CapacityReductionInvalid;
            }

            var hash = CapacityReductionsV1.ScheduleHash(term, request);
            if (await store.FindScheduleByOperationAsync(account, request.OperationKey, token) is { } prior)
            {
                return prior.ActorId == proof.ActorId && prior.RequestHash == hash && prior.Schedule.TermId == term
                    ? new ReductionScheduleCreation(prior.Schedule, false) : Errors.Billing.OperationPayloadMismatch;
            }

            if (await store.FindPreviewAsync(account, term, request.PreviewId, token) is not { } preview)
            {
                return Errors.Billing.CapacityReductionNotFound;
            }

            if (!MatchesPreview(preview, request))
            {
                return Errors.Billing.CapacityReductionSourceChanged;
            }

            var now = BillingAccountRules.StorageInstant(clock.Time.GetUtcNow());
            if (CheckPreviewTime(preview, now) is { } refusal)
            {
                return refusal;
            }

            var source = await quotes.SourceAsync(account, term, now, token);
            if (ScheduledChangeValidator.ValidateSource(source, now) is { } sourceError)
            {
                return sourceError;
            }

            if (await store.FindActiveScheduleAsync(account, term, token) is not null)
            {
                return Errors.Billing.CapacityReductionAlreadyScheduled;
            }

            var previewShops = await store.PreviewShopsMapAsync(account, preview.PreviewId, token);
            var live = await observer.ObserveAsync(account, term, source!.Shops, token);
            if (live.IsError)
            {
                return live.Errors;
            }

            if (ScheduledChangeValidator.ValidateSelection(preview, source, previewShops, live.Value,
                    request.RetainedShopIds) is { } selectionError)
            {
                return selectionError;
            }

            var checkoutSource = await orders.SourceAsync(account, term, [], token);
            var expectedRev = checkoutSource?.Prior?.CapacityRevision ?? 0;
            var retained = new HashSet<Guid>(request.RetainedShopIds);
            var schedule = BuildSchedule(preview, live.Value, request.RetainedShopIds, now);
            if (!CapacityReductionEvidence.ScheduleIsComplete(schedule, preview, source.Shops, retained, live.Value))
            {
                return Errors.Billing.CapacityReductionSourceChanged;
            }

            return await store.SaveScheduleAsync(schedule, source, live.Value, (retained, expectedRev),
                (proof.ActorId, request.OperationKey, hash, proof.ReplayId), token) switch
            {
                ReductionScheduleWrite.Saved => new ReductionScheduleCreation(schedule, true),
                ReductionScheduleWrite.AlreadyScheduled => Errors.Billing.CapacityReductionAlreadyScheduled,
                _ => Errors.Billing.CapacityReductionSourceChanged,
            };
        }, ct);
    }

    private static bool MatchesPreview(CapacityReductionPreviewV1 preview, ScheduleCapacityReductionV1 request) =>
        preview.SnapshotHash == request.PreviewSnapshotHash
        && preview.CustomerTermsVersion == request.CustomerTermsVersion
        && preview.RefundPolicyVersion == request.RefundPolicyVersion;

    private static Error? CheckPreviewTime(CapacityReductionPreviewV1 preview, DateTimeOffset now)
    {
        if (now < preview.CreatedAt)
        {
            return Errors.Billing.CapacityReductionSourceChanged;
        }

        if (now >= preview.ExpiresAt)
        {
            return Errors.Billing.CapacityReductionExpired;
        }

        return null;
    }

    private static ScheduledCapacityReductionV1 BuildSchedule(CapacityReductionPreviewV1 p,
        IReadOnlyDictionary<Guid, ReductionObservedShopV1> observed, Guid[] retainedIds, DateTimeOffset now)
    {
        var digest = ReductionTransportV1.ObservationDigest(observed.Values.Select(s =>
            (s.ShopId, s.AffiliationRequestId, s.ActiveMembers, s.SeatHash)));
        var schedule = new ScheduledCapacityReductionV1(p.AccountId, Guid.NewGuid(), p.PreviewId, p.TermId,
            "Scheduled", null, p.TargetPlanId, p.TargetPlanVersionId, p.TargetPlanVersion, p.TargetPlanName,
            p.Period, p.PriorCapacity, p.TargetCapacity, p.PriorMemberAllowance, p.TargetMemberAllowance,
            p.TargetMode, p.SourceShopCount, p.SourceShopHash, retainedIds.Length, CheckoutOrdersV1.ShopHash(retainedIds),
            p.SourceHash, digest, p.AmountPaise, p.Currency, p.PriceBasis, p.CustomerTermsVersion, p.RefundPolicyVersion,
            p.BillingTimeZone, p.CalendarVersion, p.RenewalPolicyVersion, p.AnchorLocal, p.Ordinal, p.CurrentStartsAt,
            p.CurrentPaidThrough, p.RenewalStartsAt, p.RenewalEndsAt, 0, null, null, p.SuspensionDisclosed,
            p.DevelopmentFixture, now, null, null, string.Empty);
        return schedule with { SnapshotHash = CapacityReductionsV1.ScheduleSnapshotHash(schedule) };
    }
}
