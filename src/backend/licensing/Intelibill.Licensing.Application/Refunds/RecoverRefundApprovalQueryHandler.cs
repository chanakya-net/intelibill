using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>Recovers the caller's own approval of a refund request under live payment authority and recent MFA.</summary>
public sealed class RecoverRefundApprovalQueryHandler(IManualPaymentStore admins, IRefundApprovalStore store)
{
    public Task<ErrorOr<RefundApprovalReceipt>> Handle(RecoverRefundApprovalQuery message, CancellationToken ct)
    {
        var (caller, account, request, operationKey) = message;
        return admins.InManualScopeAsync<RefundApprovalReceipt>(caller, (account, Guid.Empty), recentMfa: true,
            lockAccount: false,
            async (_, token) =>
                await store.FindAsync(account, operationKey, token) is { Receipt: var receipt }
                && receipt.RefundRequestId == request && receipt.AdminId == caller.AdminId
                    ? receipt : Errors.Refund.OperationNotFound, ct);
    }
}
