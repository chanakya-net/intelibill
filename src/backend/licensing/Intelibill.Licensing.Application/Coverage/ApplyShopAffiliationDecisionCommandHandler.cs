using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Applies a delivered affiliation decision once, under the replay identity and expiry of its signed delivery.</summary>
public sealed class ApplyShopAffiliationDecisionCommandHandler(IShopAffiliationStore store)
{
    public Task<ErrorOr<ShopAffiliationAcknowledgementV1>> Handle(ApplyShopAffiliationDecisionCommand message, CancellationToken ct)
    {
        var (decision, proof) = message;
        return store.ApplyAsync(decision, proof.Digest, proof.ReplayId, proof.ExpiresAt, ct);
    }
}
