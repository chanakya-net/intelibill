using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>Local simulator only: an outcome the simulated provider records for <paramref name="Attempt"/>.</summary>
public sealed record SimulateCheckoutCaptureCommand(VerifiedBillingDelegation Proof, Guid Account, Guid Order, Guid Attempt,
    SimulateCheckoutCaptureV1 Request)
{
    /// <summary>The proof and the request are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(SimulateCheckoutCaptureCommand);
}
