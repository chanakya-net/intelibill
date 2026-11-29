using Intelibill.Licensing.Application.Status;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>
/// The paid boundary every cancellation change is recorded against, scheduling or withdrawing: a priced paid term that
/// had started when the change was recorded, ends exactly at the change's effective instant, has room for the change's
/// shops and was never renewed into a successor term. Both handlers decide this under the billing-account lock.
/// </summary>
public static class SubscriptionCancellationEvidence
{
    public static bool FitsPaidBoundary(TermFactsRow term, bool renewed, DateTimeOffset effectiveAt, DateTimeOffset recordedAt,
        int shopCount) =>
        !renewed
        && term is { Basis: "Paid", PricePaise: not null }
        && term.StartsAt <= recordedAt
        && term.EndsAt == effectiveAt
        && term.Capacity >= shopCount;
}
