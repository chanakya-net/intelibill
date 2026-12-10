using Intelibill.Licensing.Application.Billing;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>The cancellation the caller scheduled under <paramref name="Operation"/>.</summary>
public sealed record RecoverSubscriptionCancellationQuery(VerifiedBillingDelegation Proof, Guid Account, Guid Term, Guid Operation)
{
    /// <summary>The proof is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverSubscriptionCancellationQuery);
}
