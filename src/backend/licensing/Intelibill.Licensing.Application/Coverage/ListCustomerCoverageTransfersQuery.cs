using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>The coverage transfers <paramref name="Account"/> is party to.</summary>
public sealed record ListCustomerCoverageTransfersQuery(VerifiedBillingDelegation Proof, Guid Account)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ListCustomerCoverageTransfersQuery);
}
