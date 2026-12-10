using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Changes;

/// <summary>One page of the shops reduction preview <paramref name="Preview"/> froze, after <paramref name="After"/>.</summary>
public sealed record ReadCapacityReductionPreviewShopsQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Term, Guid Preview,
    Guid? After)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCapacityReductionPreviewShopsQuery);
}
