using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;

namespace Intelibill.Licensing.Application.Entitlements;

/// <summary>
/// A shop owner's consent to an unused coverage slot assignment.
/// It carries the decoded event, the exact signed <paramref name="Body"/> and the service assertion verified for it.
/// </summary>
public sealed record RecordCoverageSlotConsentCommand(
    CoverageSlotConsentV1 Consent,
    byte[] Body,
    VerifiedServiceAssertion Proof)
{
    /// <summary>The event, the body and the proof are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecordCoverageSlotConsentCommand);
}
