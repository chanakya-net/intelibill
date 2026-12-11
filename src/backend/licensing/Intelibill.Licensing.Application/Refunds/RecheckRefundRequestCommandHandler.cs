using ErrorOr;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Payments;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>Schedules a provider lookup of one refund request under live payment authority and recent MFA.</summary>
public sealed class RecheckRefundRequestCommandHandler(IManualPaymentStore admins, IRefundRequestStore store,
    RefundApprovalClocks clocks)
{
    public Task<ErrorOr<bool>> Handle(RecheckRefundRequestCommand message, CancellationToken ct)
    {
        var (caller, account, request, simulated) = message;
        return admins.InManualScopeAsync<bool>(caller, (account, Guid.Empty), recentMfa: true, lockAccount: true,
            async (_, token) => await store.ScheduleLookupAsync(account, request,
                BillingAccountRules.StorageInstant(clocks.Lifecycle.GetUtcNow()), simulated, token)
                ? true : Errors.Refund.RequestNotFound, ct);
    }
}
