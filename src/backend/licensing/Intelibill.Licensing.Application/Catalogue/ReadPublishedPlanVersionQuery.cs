using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>Published plan version <paramref name="VersionId"/>.</summary>
public sealed record ReadPublishedPlanVersionQuery(VerifiedBillingDelegation Proof, Guid VersionId)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadPublishedPlanVersionQuery);
}
