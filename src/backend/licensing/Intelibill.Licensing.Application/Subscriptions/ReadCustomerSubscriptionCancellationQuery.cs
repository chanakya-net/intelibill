using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>The cancellation detail of <paramref name="Term"/>, one page of shops after <paramref name="After"/>.</summary>
public sealed record ReadCustomerSubscriptionCancellationQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Term, Guid? After)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ReadCustomerSubscriptionCancellationQuery);
}
