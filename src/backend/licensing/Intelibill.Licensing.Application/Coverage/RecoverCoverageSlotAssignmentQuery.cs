using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>The slot assignment request the caller saved under <paramref name="Key"/>.</summary>
public sealed record RecoverCoverageSlotAssignmentQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Term, Guid Key)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverCoverageSlotAssignmentQuery);
}
