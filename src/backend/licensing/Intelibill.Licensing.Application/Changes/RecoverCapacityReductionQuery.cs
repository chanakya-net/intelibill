using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Changes;

/// <summary>The capacity reduction the caller scheduled under <paramref name="OperationKey"/>.</summary>
public sealed record RecoverCapacityReductionQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Term, Guid OperationKey)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverCapacityReductionQuery);
}
