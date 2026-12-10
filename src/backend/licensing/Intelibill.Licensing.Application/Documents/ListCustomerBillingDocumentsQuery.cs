using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Documents;

/// <summary>A page of the invoice versions of <paramref name="Order"/>, older than <paramref name="BeforeVersion"/> when named.</summary>
public sealed record ListCustomerBillingDocumentsQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Order,
    int? BeforeVersion)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ListCustomerBillingDocumentsQuery);
}
