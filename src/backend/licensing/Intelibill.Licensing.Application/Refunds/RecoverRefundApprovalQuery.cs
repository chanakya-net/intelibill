using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>The caller's own approval of a refund request, saved under <paramref name="OperationKey"/>.</summary>
public sealed record RecoverRefundApprovalQuery(AdminSessionCaller Caller, Guid Account, Guid Request, Guid OperationKey)
{
    /// <summary>The caller's session is never printed: a dispatched message can reach a log through its text.</summary>
    public override string ToString() => nameof(RecoverRefundApprovalQuery);
}
