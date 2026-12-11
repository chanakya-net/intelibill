using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>One page of the published catalogue, after plan <paramref name="After"/> when given.</summary>
public sealed record ReadPublishedCatalogueQuery(VerifiedBillingDelegation Proof, Guid? After)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadPublishedCatalogueQuery);
}
