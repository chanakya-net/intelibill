using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// Confirms an offline payment for an accepted order; <paramref name="Command"/> is null when the body was not readable
/// JSON.
/// </summary>
public sealed record ConfirmManualPaymentCommand(AdminSessionCaller Caller, Guid Account, Guid Order, ConfirmManualPayment? Command)
{
    /// <summary>The caller's session and the payment are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ConfirmManualPaymentCommand);
}
