using ErrorOr;

namespace Intelibill.Licensing.Application.Payments;

public static class PaymentFulfilmentErrors
{
    public static Error CoverageInvalid => Error.Conflict("Payment.FulfilmentCoverageInvalid",
        "A shop in this order can no longer be covered by the paid term.");
    public static Error TrialChanged => Error.Conflict("Payment.FulfilmentTrialChanged",
        "A trial this order converts changed after the order was accepted.");
    public static Error EvidenceIncomplete => Error.Conflict("Payment.FulfilmentEvidenceIncomplete",
        "The paid term does not match its order and payment evidence.");
}

/// <summary>The fulfilment row as written, with the paid term, order and shop links it must agree with.</summary>
public sealed record FulfilledPaymentFacts(
    Guid? AttemptId,
    Guid? ManualReceiptId,
    Guid TermId,
    DateTimeOffset FulfilledAt,
    Guid? PredecessorTermId,
    DateTimeOffset? PaymentEffectiveAt,
    int? GraceDaysIncluded,
    long OrderAmountPaise,
    int? OrderCapacity,
    int OrderShopCount,
    string? OrderStartRule,
    string? OrderPeriod,
    bool OrderQuotedFreshStart,
    int? OrderTrialShopCount,
    Guid? OrderTermId,
    string TermBasis,
    long TermPricePaise,
    string TermPeriod,
    DateTime TermAnchorLocal,
    string TermTimeZone,
    string TermCalendarVersion,
    int TermOrdinal,
    int TermMemberAllowance,
    int TermCapacity,
    string TermMode,
    DateTimeOffset TermStartsAt,
    DateTimeOffset TermEndsAt,
    int LinkedShops,
    DateTimeOffset? CapturedAt,
    DateTimeOffset? PlanSwitchAt,
    long? OrderNewPricePaise,
    long? OrderCreditPaise,
    long? OrderPriorPricePaise,
    DateTimeOffset? OrderPriorStartsAt,
    DateTimeOffset? OrderPriorEndsAt,
    DateTimeOffset OrderCreatedAt,
    DateTimeOffset OrderExpiresAt,
    int? OrderMembersPerShop,
    bool MissingPriorShop);

/// <summary>Whether the money source shows this fulfilment, and any review case that forbids it.</summary>
public sealed record FulfilmentPaymentFacts(
    bool AttemptFulfilledEvent,
    bool ReceiptFound,
    Guid? ReceiptTermId,
    string? ReceiptReviewReason,
    DateTimeOffset? ReceiptReceivedAt,
    bool ReceiptHeld,
    bool ReceiptCoverageRecovered,
    bool UnrecoveredCoverageCase,
    bool RefusedRestorationCase);

public sealed record FreshStartFacts(string Kind, Guid TermId, DateTimeOffset ReadyAt, DateTimeOffset EffectiveAt,
    long? ReleasedRevision);

public sealed record RestorationHoldFacts(Guid? AttemptId, Guid? ManualReceiptId, DateTimeOffset HeldAt, string? Restriction,
    long? AccountRevision);

/// <summary>The term a renewal extends, its latest applied capacity increase, refund boundary and open reductions.</summary>
public sealed record PredecessorTermFacts(
    string Basis,
    string TimeZone,
    string Period,
    string CalendarVersion,
    DateTime AnchorLocal,
    int Ordinal,
    DateTimeOffset EndsAt,
    int Capacity,
    string Mode,
    DateTimeOffset? RefundAccessEndsAt,
    int? IncreasedCapacity,
    int OpenReductions,
    int ReviewReductions,
    int UnsettledReviewReductions,
    int AffiliatedShops,
    int LinkedShops,
    DateTimeOffset StartsAt,
    long? PricePaise);

/// <summary>The scheduled reduction this renewal applied, and how many of its links are retained reduction shops.</summary>
public sealed record AppliedReductionFacts(int TargetCapacity, string TargetMode, int TargetMemberAllowance,
    int RetainedShopCount, int RetainedLinks);

/// <summary>Everything a written payment fulfilment must agree with, read in its own transaction before commit.</summary>
public sealed record PaymentFulfilmentEvidence(
    FulfilledPaymentFacts Fulfilment,
    FulfilmentPaymentFacts Payment,
    FreshStartFacts? Fresh,
    RestorationHoldFacts? Hold,
    int TrialConversionsAtStart,
    PredecessorTermFacts? Predecessor,
    AppliedReductionFacts? Reduction,
    long? SwitchFundingPaise = null);
