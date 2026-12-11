using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>A coverage transfer from <paramref name="Source"/>, as the transferred shop's owner reviews it.</summary>
public sealed record ReadCoverageTransferForOwnerQuery(VerifiedBillingDelegation Proof, Guid Source, Guid Shop, Guid Transfer)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCoverageTransferForOwnerQuery);
}
