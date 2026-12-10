using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>The coverage replacement the caller scheduled under <paramref name="Key"/>.</summary>
public sealed record RecoverCoverageReplacementQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Term, Guid Key)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverCoverageReplacementQuery);
}
