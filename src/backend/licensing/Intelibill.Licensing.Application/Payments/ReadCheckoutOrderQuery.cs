using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// An order's quote: <paramref name="Id"/> is the order when <paramref name="Operation"/> is null, else the key of the
/// <c>create</c> or <c>accept</c> operation to recover.
/// </summary>
public sealed record ReadCheckoutOrderQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Id, string? Operation)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCheckoutOrderQuery);
}
