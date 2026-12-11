using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Trials;

/// <summary>A shop owner's trial consent, delivered by the merchant under the verified signed <paramref name="Proof"/>.</summary>
public sealed record ApplyShopTrialConsentCommand(ShopTrialConsentV1 Consent, TrialDeliveryProof Proof)
{
    /// <summary>The consent and the proof are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ApplyShopTrialConsentCommand);
}
