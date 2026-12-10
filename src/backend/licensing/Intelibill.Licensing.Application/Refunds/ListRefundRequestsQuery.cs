using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>A page of the account's refund requests after <paramref name="After"/>.</summary>
public sealed record ListRefundRequestsQuery(VerifiedBillingDelegation Proof, Guid Account, Guid? After)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ListRefundRequestsQuery);
}
