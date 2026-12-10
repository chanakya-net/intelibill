using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>The closures of shop <paramref name="Shop"/> its owner may ask to reopen.</summary>
public sealed record ListShopReopeningChoicesQuery(VerifiedBillingDelegation Proof, Guid Shop, ReopeningOwnerRequestV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ListShopReopeningChoicesQuery);
}
