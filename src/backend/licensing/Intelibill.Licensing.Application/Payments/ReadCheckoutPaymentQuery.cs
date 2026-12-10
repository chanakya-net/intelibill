using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>The payment state of <paramref name="Order"/>.</summary>
public sealed record ReadCheckoutPaymentQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Order)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCheckoutPaymentQuery);
}
