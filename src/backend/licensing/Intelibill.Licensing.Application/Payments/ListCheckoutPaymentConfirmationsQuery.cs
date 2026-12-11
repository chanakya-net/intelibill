using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>The provider confirmations of <paramref name="Order"/> after <paramref name="After"/>.</summary>
public sealed record ListCheckoutPaymentConfirmationsQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Order, Guid? After)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ListCheckoutPaymentConfirmationsQuery);
}
