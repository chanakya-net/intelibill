using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Affiliation request <paramref name="RequestId"/> for <paramref name="Shop"/>, as the shop's owner reads it.</summary>
public sealed record ReadShopAffiliationForOwnerQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Shop, Guid RequestId)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadShopAffiliationForOwnerQuery);
}
