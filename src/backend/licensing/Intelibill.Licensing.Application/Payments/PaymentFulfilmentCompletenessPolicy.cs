using Intelibill.Licensing.Domain.Policies;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// A written payment fulfilment is complete when its paid term, shop links and money source all agree with the
/// accepted order, and a renewal continues its prior term. Checked after the rows are written and before any
/// entitlement is published, in the same transaction and under the billing-account lock.
/// </summary>
public static class PaymentFulfilmentCompletenessPolicy
{
    private const string RestoredAccess = "RestoredAccess";
    private static readonly TimeSpan RestoredAccessGap = TimeSpan.FromHours(168);

#pragma warning disable CA1062 // An explicit null guard on e would change exception behavior.
    public static bool Complete(PaymentFulfilmentEvidence e) =>
        Price(e.Fulfilment) && Capacity(e.Fulfilment) && ShopCounts(e.Fulfilment) && PaymentEvidence(e) &&
        FreshStart(e) && ExtendsQuotedTerm(e.Fulfilment) && PredecessorContinuity(e) && CapacityCarried(e);
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on f would change exception behavior.
    /// <summary>A switch freezes the new package price on the term and collects only the difference on its order.</summary>
    public static bool Price(FulfilledPaymentFacts f)
    {
        if (f.TermBasis != "Paid")
        {
            return false;
        }

        if (f.OrderStartRule != CheckoutPlanSwitchV1.Rule)
        {
            return f.PlanSwitchAt is null && f.OrderNewPricePaise is null && f.TermPricePaise == f.OrderAmountPaise;
        }

        return f.OrderNewPricePaise is > 0 and <= CheckoutOrdersV1.MaxPaise && f.TermPricePaise == f.OrderNewPricePaise
            && f.OrderCreditPaise is >= 0 && f.OrderCreditPaise < f.TermPricePaise
            && f.OrderAmountPaise == f.TermPricePaise - f.OrderCreditPaise;
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on f would change exception behavior.
    public static bool Capacity(FulfilledPaymentFacts f) => f.TermCapacity == f.OrderCapacity;
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on f would change exception behavior.
    public static bool ShopCounts(FulfilledPaymentFacts f) => f.LinkedShops == f.OrderShopCount;
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on e would change exception behavior.
    /// <summary>
    /// An online payment records its OrderFulfilled event. A manual receipt names this term, or its review reason is
    /// resolved by this transaction: an applied reduction, a restoration hold, or a recovered coverage review. No
    /// unrecovered coverage case or refused restoration case may stand against the same money.
    /// </summary>
    public static bool PaymentEvidence(PaymentFulfilmentEvidence e)
    {
        var f = e.Fulfilment;
        var p = e.Payment;
        if (f.AttemptId is not null && !p.AttemptFulfilledEvent)
        {
            return false;
        }

        if (f.ManualReceiptId is not null && !ReceiptResolved(f, p, e.Reduction is not null))
        {
            return false;
        }

        return !p.UnrecoveredCoverageCase && !p.RefusedRestorationCase;
    }
#pragma warning restore CA1062

    private static bool ReceiptResolved(FulfilledPaymentFacts f, FulfilmentPaymentFacts p, bool reductionApplied) =>
        p.ReceiptFound && p.ReceiptReviewReason switch
        {
            null => p.ReceiptTermId == f.TermId,
            "ReductionPending" => reductionApplied,
            "RestorationPending" => p.ReceiptHeld,
            "CoverageChanged" => p.ReceiptCoverageRecovered,
            _ => false,
        };

#pragma warning disable CA1062 // An explicit null guard on e would change exception behavior.
    /// <summary>
    /// Without a recorded fresh start the order must be a plain renewal with no restoration hold. With one, the
    /// first period starts at the fresh start's ready time on its own anchor, any hold was released by it, and the
    /// fresh-start kind agrees with the order's start rule and its converted trials.
    /// </summary>
    public static bool FreshStart(PaymentFulfilmentEvidence e)
    {
        var f = e.Fulfilment;
        if (e.Fresh is not { } fresh)
        {
            return e.Hold is null && f.OrderStartRule == CheckoutRenewalPolicy.Renewal;
        }

        return fresh.TermId == f.TermId && fresh.ReadyAt == f.FulfilledAt &&
            fresh.EffectiveAt == (f.CapturedAt ?? e.Payment.ReceiptReceivedAt) && HoldReleased(f, fresh, e.Hold) &&
            FirstPeriod(f, fresh) && FreshKindMatches(f, fresh) && (f.OrderTrialShopCount ?? 0) == e.TrialConversionsAtStart;
    }
#pragma warning restore CA1062

    private static bool HoldReleased(FulfilledPaymentFacts f, FreshStartFacts fresh, RestorationHoldFacts? hold) =>
        hold is null || hold.AttemptId == f.AttemptId && hold.ManualReceiptId == f.ManualReceiptId &&
        fresh.ReadyAt >= hold.HeldAt && hold.Restriction switch
        {
            null or "Unrestricted" => true,
            "Trading" or "Security" => fresh.ReleasedRevision >= hold.AccountRevision,
            _ => false,
        };

    private static bool FirstPeriod(FulfilledPaymentFacts f, FreshStartFacts fresh)
    {
        var whole = new DateTimeOffset(fresh.ReadyAt.Ticks - fresh.ReadyAt.Ticks % TimeSpan.TicksPerSecond, fresh.ReadyAt.Offset);
        var roundUp = f.OrderQuotedFreshStart || fresh.Kind == CheckoutPlanSwitchV1.Rule;
        var startsAt = roundUp && whole != fresh.ReadyAt ? whole.AddSeconds(1) : whole;
        var period = f.TermPeriod == "Month" ? BillingPeriod.Month : BillingPeriod.Year;
        var endsAt = BillingCalendar.TryBoundary(new(f.TermAnchorLocal, BillingCalendar.Zone, period), 1);
        return f.TermOrdinal == 0 && f.TermPeriod == f.OrderPeriod && f.TermStartsAt == startsAt &&
            f.TermAnchorLocal == BillingCalendar.LocalStart(f.TermStartsAt) && f.TermEndsAt == endsAt;
    }

    private static bool FreshKindMatches(FulfilledPaymentFacts f, FreshStartFacts fresh) => fresh.Kind switch
    {
        CheckoutPlanSwitchV1.Rule => f.OrderStartRule == CheckoutPlanSwitchV1.Rule && f.PredecessorTermId is not null &&
            f.PlanSwitchAt == f.TermStartsAt && f.PaymentEffectiveAt == fresh.EffectiveAt,
        RestoredAccess => f.OrderStartRule == RestoredAccess && f.PredecessorTermId is not null &&
            f.PaymentEffectiveAt == fresh.EffectiveAt,
        "TrialConversion" => f.OrderStartRule == CheckoutRenewalPolicy.FirstPurchase && f.PredecessorTermId is null &&
            f.OrderTrialShopCount > 0,
        _ => f.OrderStartRule == CheckoutRenewalPolicy.FirstPurchase && f.PredecessorTermId is null &&
            (f.OrderTrialShopCount ?? 0) == 0,
    };

#pragma warning disable CA1062 // An explicit null guard on f would change exception behavior.
    /// <summary>A fulfilment extends exactly the term its order quoted, or none for a first purchase.</summary>
    public static bool ExtendsQuotedTerm(FulfilledPaymentFacts f) => f.OrderTermId == f.PredecessorTermId;
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on e would change exception behavior.
    /// <summary>
    /// A renewal continues a paid prior term on the same zone, period and calendar. A restored-access fresh start
    /// begins a new anchor no earlier than a week after the prior access ended (or its refund boundary), without
    /// grace; an ordinary renewal takes the next period of the same anchor, starting where the prior term ended.
    /// </summary>
    public static bool PredecessorContinuity(PaymentFulfilmentEvidence e)
    {
        var f = e.Fulfilment;
        if (f.PredecessorTermId is null)
        {
            return true;
        }

        if (e.Predecessor is not { Basis: "Paid" } prior || f.TermTimeZone != prior.TimeZone ||
            f.TermCalendarVersion != prior.CalendarVersion)
        {
            return false;
        }

        if (e.Fresh?.Kind == CheckoutPlanSwitchV1.Rule)
        {
            return SwitchesQuotedPeriod(f, prior, e.SwitchFundingPaise);
        }

        if (f.TermPeriod != prior.Period)
        {
            return false;
        }

        if (e.Fresh?.Kind != RestoredAccess)
        {
            return f.TermAnchorLocal == prior.AnchorLocal && f.TermOrdinal == prior.Ordinal + 1 && f.TermStartsAt == prior.EndsAt;
        }

        var boundary = prior.RefundAccessEndsAt ?? prior.EndsAt + RestoredAccessGap;
        return f.TermOrdinal == 0 && f.TermStartsAt >= boundary && f.PaymentEffectiveAt >= boundary && f.GraceDaysIncluded == 0;
    }
#pragma warning restore CA1062

    private static bool SwitchesQuotedPeriod(FulfilledPaymentFacts f, PredecessorTermFacts prior, long? funded)
    {
        if (prior.PricePaise is not { } price || f.OrderPriorPricePaise != price
            || f.OrderPriorStartsAt != prior.StartsAt || f.OrderPriorEndsAt != prior.EndsAt || f.FulfilledAt >= prior.EndsAt
            || f.FulfilledAt >= f.OrderExpiresAt || f.TermStartsAt < prior.StartsAt
            || f.GraceDaysIncluded != 0 || prior.RefundAccessEndsAt is not null)
        {
            return false;
        }

        var credit = ProrationPolicy.FundedUnusedCredit(price, funded, prior.StartsAt, prior.EndsAt, f.OrderCreatedAt);
        return credit is not null && f.OrderCreditPaise == credit;
    }

#pragma warning disable CA1062 // An explicit null guard on e would change exception behavior.
    /// <summary>
    /// A renewal applying a scheduled reduction takes its target capacity, mode and member allowance and links
    /// exactly its retained shops. Any other renewal keeps the prior capacity (after its latest applied increase),
    /// waits for no open reduction, and links every shop the prior term covered.
    /// </summary>
    public static bool CapacityCarried(PaymentFulfilmentEvidence e)
    {
        var f = e.Fulfilment;
        if (f.PredecessorTermId is null)
        {
            return true;
        }

        if (e.Predecessor is not { } prior)
        {
            return false;
        }

        if (e.Reduction is { } r)
        {
            return f.TermCapacity == r.TargetCapacity && f.TermMode == r.TargetMode &&
                f.TermMemberAllowance == r.TargetMemberAllowance && f.LinkedShops == r.RetainedShopCount &&
                r.RetainedLinks == r.RetainedShopCount;
        }

        if (e.Fresh?.Kind == CheckoutPlanSwitchV1.Rule)
        {
            return !f.MissingPriorShop && prior.OpenReductions == 0 && prior.ReviewReductions == 0
                && f.TermMemberAllowance == f.OrderMembersPerShop && f.TermCapacity >= (prior.IncreasedCapacity ?? prior.Capacity)
                && f.TermMode == (f.TermCapacity > 1 ? "Grouped" : "Independent");
        }

        var restored = e.Fresh?.Kind == RestoredAccess;
        var blocked = prior.OpenReductions > 0 || (restored ? prior.UnsettledReviewReductions : prior.ReviewReductions) > 0;
        return f.TermCapacity == (prior.IncreasedCapacity ?? prior.Capacity) &&
            f.TermMode == (prior.IncreasedCapacity > 1 ? "Grouped" : prior.Mode) && !blocked &&
            f.LinkedShops == prior.AffiliatedShops + prior.LinkedShops;
    }
#pragma warning restore CA1062
}
