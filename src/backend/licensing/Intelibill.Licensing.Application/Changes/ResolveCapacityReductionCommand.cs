using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Changes;

/// <summary>The owner's resolution of scheduled reduction <paramref name="ScheduleId"/> after drift.</summary>
public sealed record ResolveCapacityReductionCommand(VerifiedBillingDelegation Proof, Guid Account, Guid Term, Guid ScheduleId,
    ResolveCapacityReductionV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ResolveCapacityReductionCommand);
}
