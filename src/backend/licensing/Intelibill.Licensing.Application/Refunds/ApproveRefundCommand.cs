using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>
/// Approves a refund request with its reserved amount and access treatment; <paramref name="Command"/> is null when the
/// body was not readable JSON.
/// </summary>
public sealed record ApproveRefundCommand(AdminSessionCaller Caller, Guid Account, Guid Request, ApproveRefund? Command)
{
    /// <summary>The caller's session and the approval are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(ApproveRefundCommand);
}
