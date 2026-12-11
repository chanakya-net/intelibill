using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>The bytes of the invoice version <paramref name="Version"/> of <paramref name="Order"/>.</summary>
public sealed record ReadCustomerBillingDocumentContentQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Order,
    Guid Version)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCustomerBillingDocumentContentQuery);
}
