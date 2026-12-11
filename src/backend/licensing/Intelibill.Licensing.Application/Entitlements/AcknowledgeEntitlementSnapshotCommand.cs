using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;

namespace Intelibill.Licensing.Application.Entitlements;

/// <summary>
/// The merchant's acknowledgement of an entitlement snapshot.
/// It carries the decoded event, the exact signed <paramref name="Body"/> and the service assertion verified for it.
/// </summary>
public sealed record AcknowledgeEntitlementSnapshotCommand(
    EntitlementAcknowledgementV1 Acknowledgement,
    byte[] Body,
    VerifiedServiceAssertion Proof)
{
    /// <summary>The event, the body and the proof are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(AcknowledgeEntitlementSnapshotCommand);
}
