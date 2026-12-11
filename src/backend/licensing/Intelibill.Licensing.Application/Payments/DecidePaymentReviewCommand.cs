using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// A decision on one payment review case; <paramref name="Command"/> is null when the body was not readable JSON.
/// </summary>
public sealed record DecidePaymentReviewCommand(AdminSessionCaller Caller, Guid Account, Guid Case, ReviewPaymentCommand? Command)
{
    /// <summary>The caller's session and the decision are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(DecidePaymentReviewCommand);
}
