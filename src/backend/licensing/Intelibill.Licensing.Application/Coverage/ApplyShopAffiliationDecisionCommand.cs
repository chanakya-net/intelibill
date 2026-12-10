using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>A shop owner's affiliation decision, delivered by the merchant under the verified signed <paramref name="Proof"/>.</summary>
public sealed record ApplyShopAffiliationDecisionCommand(ShopAffiliationDecisionV1 Decision, VerifiedAffiliationDelivery Proof)
{
    /// <summary>The decision and the proof are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ApplyShopAffiliationDecisionCommand);
}
