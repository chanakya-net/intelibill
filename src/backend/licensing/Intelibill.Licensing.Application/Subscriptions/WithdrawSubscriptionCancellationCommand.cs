using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>The owner's withdrawal of the cancellation scheduled for <paramref name="Term"/>.</summary>
public sealed record WithdrawSubscriptionCancellationCommand(VerifiedBillingDelegation Proof, Guid Account, Guid Term,
    WithdrawSubscriptionCancellationV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(WithdrawSubscriptionCancellationCommand);
}
