using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Status;

/// <summary>The merchant's status read of <paramref name="Shop"/>, under the verified actor-scoped delegation.</summary>
public sealed record ReadCustomerShopStatusQuery(VerifiedBillingDelegation Proof, Guid Shop)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCustomerShopStatusQuery);
}
