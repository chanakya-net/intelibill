using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>A slot assignment of <paramref name="Account"/>, as the owner of <paramref name="Shop"/> reviews it.</summary>
public sealed record ReadCoverageSlotForOwnerQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Shop, Guid Assignment)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCoverageSlotForOwnerQuery);
}
