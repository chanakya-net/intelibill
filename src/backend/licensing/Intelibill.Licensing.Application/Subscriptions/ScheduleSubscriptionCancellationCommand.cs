using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Subscriptions;

/// <summary>The owner's cancellation of <paramref name="Term"/> at its paid boundary.</summary>
public sealed record ScheduleSubscriptionCancellationCommand(VerifiedBillingDelegation Proof, Guid Account, Guid Term,
    ScheduleSubscriptionCancellationV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ScheduleSubscriptionCancellationCommand);
}
