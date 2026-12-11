using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>A coverage replacement of one paid shop by another at <paramref name="Term"/>'s renewal.</summary>
public sealed record ScheduleCoverageReplacementCommand(VerifiedBillingDelegation Proof, Guid Account, Guid Term,
    ScheduleCoverageReplacementV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ScheduleCoverageReplacementCommand);
}
