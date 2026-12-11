using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>One page of the shops capacity-increase quote <paramref name="Quote"/> froze, after <paramref name="After"/>.</summary>
public sealed record ReadCapacityChangeShopsQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Term, Guid Quote,
    Guid? After)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCapacityChangeShopsQuery);
}
