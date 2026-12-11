using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>One coverage transfer <paramref name="Account"/> is party to.</summary>
public sealed record ReadCoverageTransferQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Transfer)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCoverageTransferQuery);
}
