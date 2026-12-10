using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>One page of <paramref name="Term"/>'s early replacement exception preview and requests.</summary>
public sealed record ReadCoverageReplacementExceptionsQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Term, int Page)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCoverageReplacementExceptionsQuery);
}
