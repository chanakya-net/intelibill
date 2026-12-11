using Intelibill.Licensing.Domain.ValueObjects;

namespace Intelibill.Licensing.Domain.Policies;

/// <summary>
/// Seven elapsed days of grace after an eligible paid term, <c>[paidThrough, paidThrough + 7 days)</c>, fixed by
/// the original boundary. Trial, courtesy and temporary access, an effective scheduled cancellation
/// at or before the boundary, a term already renewed by a paid successor and incomplete evidence never receive grace.
/// Nothing is scheduled or written.
/// </summary>
public static class GracePolicy
{
    public const string Version = "access-grace/1";
    public static readonly TimeSpan EligiblePaidGrace = TimeSpan.FromDays(7);

#pragma warning disable CA1062 // An explicit null guard on facts would change exception behavior.
    public static DateTimeOffset? GraceEndsAt(SubscriptionAccessFacts facts) =>
        IsEligible(facts) ? facts.EndsAt + EligiblePaidGrace : null;
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on facts would change exception behavior.
    public static bool IsEligible(SubscriptionAccessFacts facts) =>
        facts.Evidence == TermEvidenceState.Complete && facts.Basis == SubscriptionBasis.Paid && !facts.RenewedAtEnd
        && !(facts.Cancellation is { IsEffective: true } cancellation && cancellation.EffectiveAt <= facts.EndsAt);
#pragma warning restore CA1062
}
