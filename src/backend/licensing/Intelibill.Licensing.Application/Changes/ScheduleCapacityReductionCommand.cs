using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Changes;

/// <summary>The owner's confirmed capacity reduction of <paramref name="Term"/> at renewal.</summary>
public sealed record ScheduleCapacityReductionCommand(VerifiedBillingDelegation Proof, Guid Account, Guid Term,
    ScheduleCapacityReductionV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ScheduleCapacityReductionCommand);
}
