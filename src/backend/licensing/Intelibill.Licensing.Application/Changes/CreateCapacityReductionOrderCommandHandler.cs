using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Changes;

/// <summary>Converts a scheduled reduction into its renewal checkout order, once the live shops still fit the schedule.</summary>
public sealed class CreateCapacityReductionOrderCommandHandler(IBillingDelegationAccess access, IScheduledCapacityReductionStore store,
    ICapacityChangeQuoteStore quotes, ICheckoutOrderStore orders, IMerchantReductionObserver observer, CheckoutClock clock)
{
    public Task<ErrorOr<CheckoutQuoteV1>> Handle(CreateCapacityReductionOrderCommand message, CancellationToken ct)
    {
        var (proof, account, term, scheduleId, request) = message;
        return access.ExecuteAsync<CheckoutQuoteV1>(proof, async (_, token) =>
        {
            if (!await store.IsLiveOwnerAsync(account, proof.ActorId, token))
                return BillingDelegationErrors.Denied;
            if (!request.IsValid()) return CheckoutOrderErrors.Invalid;
            if (await store.FindScheduleAsync(account, term, scheduleId, token) is not { Schedule: var schedule })
                return CapacityReductionErrors.NotFound;
            if (schedule.SnapshotHash != request.SnapshotHash)
                return CheckoutOrderErrors.Changed;

            var hash = CheckoutOrdersV1.Digest(CapacityReductionsV1.Policy, "order", term, scheduleId, request.SnapshotHash);
            if (await orders.FindAsync(account, request.OperationKey, true, token) is { } reused)
                return reused.ActorId == proof.ActorId && reused.RequestHash == hash
                    ? reused.Quote : BillingAccountErrors.PayloadMismatch;
            if (schedule.State != "Scheduled")
                return CapacityReductionErrors.AlreadyFunded;

            var now = BillingAccountRules.StorageInstant(clock.Time.GetUtcNow());
            if (await store.FindReusableOrderAsync(account, scheduleId, now, token) is { } existingOrderId &&
                await orders.FindAsync(account, existingOrderId, false, token) is { } prior)
                return prior.ActorId == proof.ActorId && prior.RequestHash == hash
                    ? prior.Quote : BillingAccountErrors.PayloadMismatch;

            var source = await quotes.SourceAsync(account, term, now, token);
            if (ScheduledChangeValidator.ValidateSource(source, now) is { } sourceError)
                return sourceError == CapacityReductionErrors.SourceChanged ? CheckoutOrderErrors.Changed : sourceError;
            if (source!.Hash() != schedule.SourceHash || source.Suspended != schedule.SuspensionDisclosed)
                return CheckoutOrderErrors.Changed;

            var frozenShops = await store.ScheduleShopsAsync(account, scheduleId, token);
            var live = await observer.ObserveAsync(account, term, source.Shops, token);
            if (live.IsError) return live.Errors;
            var drift = ScheduledChangeValidator.CheckLiveFit(schedule, frozenShops, live.Value);
            if (drift is { } driftError) return driftError;

            var checkoutSource = await orders.SourceAsync(account, term, [], token);
            if (checkoutSource?.Prior is not { } priorTerm) return CheckoutOrderErrors.Changed;
            // A retained shop is ordered only under the affiliation the schedule froze for it.
            var retainedSet = frozenShops.Where(s => s.Retained).Select(s => (s.ShopId, s.AffiliationRequestId)).ToHashSet();
            var retainedCheckoutShops = checkoutSource.Shops.Where(s => retainedSet.Contains((s.ShopId, s.RequestId))).ToArray();
            if (retainedCheckoutShops.Length != schedule.RetainedShopCount) return CheckoutOrderErrors.Changed;

            var order = BuildOrder(schedule, checkoutSource, priorTerm, now);
            var orderSource = new CheckoutSource(retainedCheckoutShops, priorTerm);
            if (!await orders.SaveAsync(order, orderSource, proof.ActorId, request.OperationKey, hash, proof.ReplayId, token))
                return CheckoutOrderErrors.Changed;
            var saved = await orders.FindAsync(account, order.OrderId, false, token);
            return saved is null ? CheckoutOrderErrors.Changed : saved.Quote;
        }, ct);
    }

    private static CheckoutQuoteV1 BuildOrder(ScheduledCapacityReductionV1 s, CheckoutSource fullSource,
        CheckoutRenewalSource prior, DateTimeOffset now)
    {
        var period = s.Period == "Month" ? BillingPeriod.Month : BillingPeriod.Year;
        var anchor = new BillingAnchor(prior.AnchorLocal, BillingCalendar.Zone, period);
        var decision = RenewalPolicy.DetermineTerm(new(period, now, SubscriptionBasis.Paid, prior.EndsAt, anchor,
            prior.Ordinal, AcceptedQuote: true));
        var grace = decision.Start == RenewalStart.PriorPaidThrough ? decision.IncludedGraceDays : 0;
        var quote = new CheckoutQuoteV1(s.AccountId, Guid.NewGuid(), 1, s.TargetPlanId, s.TargetPlanVersionId,
            s.TargetPlanVersion, s.TargetPlanName, s.Period, s.TermId, s.TargetCapacity, s.TargetMemberAllowance,
            s.RetainedShopCount, s.RetainedShopHash, fullSource.Hash(), s.AmountPaise, s.Currency, s.PriceBasis,
            s.CustomerTermsVersion, s.RefundPolicyVersion, s.BillingTimeZone, s.CalendarVersion, s.RenewalPolicyVersion,
            CheckoutRenewalPolicy.Renewal, s.EffectiveAt, s.RenewalEndsAt, grace, s.AnchorLocal, s.Ordinal,
            now, now + CheckoutQuotePolicy.Lifetime, s.DevelopmentFixture, string.Empty,
            Reduction: new(s.ScheduleId, s.SnapshotHash, s.SourceShopCount, s.SourceShopHash));
        return quote with { SnapshotHash = CheckoutOrdersV1.SnapshotHash(quote) };
    }
}
