using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Changes;

/// <summary>Resolves a funded reduction that drifted from its order, once the live shops fit the schedule again.</summary>
public sealed class ResolveCapacityReductionCommandHandler(IBillingDelegationAccess access, IScheduledCapacityReductionStore store,
    ICapacityChangeQuoteStore quotes, IMerchantReductionObserver observer, CheckoutClock clock)
{
    public Task<ErrorOr<ScheduledCapacityReductionV1>> Handle(ResolveCapacityReductionCommand message, CancellationToken ct)
    {
        var (proof, account, term, scheduleId, request) = message;
        return access.ExecuteAsync<ScheduledCapacityReductionV1>(proof, async (_, token) =>
        {
            if (!request.IsValid()) return CapacityReductionErrors.Invalid;
            var hash = CapacityReductionsV1.ResolveHash(term, scheduleId, request);
            if (await store.FindResolutionByOperationAsync(account, request.OperationKey, token) is { } prior)
            {
                if (prior.ActorId != proof.ActorId || prior.ScheduleId != scheduleId || prior.RequestHash != hash)
                    return BillingAccountErrors.PayloadMismatch;
                return (await store.FindScheduleAsync(account, term, scheduleId, token)) is { Schedule: var replay }
                    ? replay : CapacityReductionErrors.NotFound;
            }

            if (await store.FindScheduleAsync(account, term, scheduleId, token) is not { Schedule: var schedule })
                return CapacityReductionErrors.NotFound;
            if (schedule.SnapshotHash != request.SnapshotHash || schedule.ResolutionGeneration != request.ExpectedGeneration)
                return CapacityReductionErrors.SourceChanged;
            if (schedule.State != "NeedsResolution")
                return CapacityReductionErrors.SourceChanged;

            var now = BillingAccountRules.StorageInstant(clock.Time.GetUtcNow());
            var source = await quotes.SourceAsync(account, term, now, token);
            if (source is not { CompleteEvidence: true, Superseded: false, Closed: false, CancellationRevision: var rev } ||
                rev % 2 != 0 || source.Hash() != schedule.SourceHash || source.Suspended != schedule.SuspensionDisclosed ||
                now >= schedule.RenewalEndsAt)
                return CapacityReductionErrors.SourceChanged;

            var frozenShops = await store.ScheduleShopsAsync(account, scheduleId, token);
            var live = await observer.ObserveAsync(account, term, source.Shops, token);
            if (live.IsError) return live.Errors;
            if (ScheduledChangeValidator.CheckLiveFit(schedule, frozenShops, live.Value) is { } drift) return drift;

            var queued = await store.ResolveAndQueueAsync(schedule, frozenShops, live.Value, proof.ActorId,
                request.OperationKey, hash, proof.ReplayId, now, token);
            if (!queued) return CapacityReductionErrors.SourceChanged;
            return (await store.FindScheduleAsync(account, term, scheduleId, token))!.Schedule;
        }, ct);
    }
}
