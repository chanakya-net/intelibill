using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// A billing contact's verification and opt-in from the standalone proof page, where the emailed proof token is the
/// credential.
/// </summary>
public sealed record ConfirmBillingContactProofCommand(Guid Account, Guid Contact, ConfirmBillingContactConsentRequestV1 Request)
{
    /// <summary>The email and the proof token are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ConfirmBillingContactProofCommand);
}
