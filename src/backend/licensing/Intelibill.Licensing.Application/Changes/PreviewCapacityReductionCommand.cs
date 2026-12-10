using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Changes;

/// <summary>A renewal capacity reduction preview for <paramref name="Term"/>.</summary>
public sealed record PreviewCapacityReductionCommand(VerifiedBillingDelegation Proof, Guid Account, Guid Term,
    CreateCapacityReductionPreviewV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(PreviewCapacityReductionCommand);
}
