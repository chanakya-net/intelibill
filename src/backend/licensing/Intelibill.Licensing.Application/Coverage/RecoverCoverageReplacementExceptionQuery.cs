using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>The early replacement exception the caller requested under <paramref name="Key"/>.</summary>
public sealed record RecoverCoverageReplacementExceptionQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Term, Guid Key)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverCoverageReplacementExceptionQuery);
}
