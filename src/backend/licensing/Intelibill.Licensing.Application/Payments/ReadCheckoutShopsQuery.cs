using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// A page of shops after <paramref name="After"/>: the shops of <paramref name="Order"/>, or the account's shops a new
/// order can cover when no order is named.
/// </summary>
public sealed record ReadCheckoutShopsQuery(VerifiedBillingDelegation Proof, Guid Account, Guid? Order, Guid? After)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCheckoutShopsQuery);
}
