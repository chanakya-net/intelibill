using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>A proposal to transfer one shop's coverage from <paramref name="Source"/> to another billing account.</summary>
public sealed record RequestCoverageTransferCommand(VerifiedBillingDelegation Proof, Guid Source, Guid Term,
    RequestCoverageTransferV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RequestCoverageTransferCommand);
}
