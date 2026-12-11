using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>The closure of shop <paramref name="Shop"/>.</summary>
public sealed record CloseShopCommand(VerifiedBillingDelegation Proof, Guid Shop, ShopClosureRequestV1 Input)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(CloseShopCommand);
}
