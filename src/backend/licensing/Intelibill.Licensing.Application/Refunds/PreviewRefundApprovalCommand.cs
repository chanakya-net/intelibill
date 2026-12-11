using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>
/// What approving a refund request would reserve and do to access; <paramref name="Command"/> is null when the body was
/// not readable JSON.
/// </summary>
public sealed record PreviewRefundApprovalCommand(AdminSessionCaller Caller, Guid Account, Guid Request, PreviewRefundApproval? Command)
{
    /// <summary>The caller's session and the review are never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(PreviewRefundApprovalCommand);
}
