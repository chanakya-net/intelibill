using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>An early replacement exception of <paramref name="Account"/>, as the outgoing shop's owner reviews it.</summary>
public sealed record ReadCoverageReplacementExceptionForOwnerQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Shop,
    Guid ExceptionId)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCoverageReplacementExceptionForOwnerQuery);
}
