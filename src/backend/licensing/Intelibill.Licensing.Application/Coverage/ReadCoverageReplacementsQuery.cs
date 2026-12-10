using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>One page of <paramref name="Term"/>'s replacement preview and scheduled replacements.</summary>
public sealed record ReadCoverageReplacementsQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Term, int Page)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCoverageReplacementsQuery);
}
