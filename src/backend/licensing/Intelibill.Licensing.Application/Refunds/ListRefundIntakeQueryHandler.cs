using ErrorOr;
using Intelibill.Licensing.Application.Payments;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>Reads an account's refund request intake under live payment authority.</summary>
public sealed class ListRefundIntakeQueryHandler(IManualPaymentStore admins, IRefundRequestStore store)
{
    public Task<ErrorOr<RefundIntakePage>> Handle(ListRefundIntakeQuery message, CancellationToken ct)
    {
        var (caller, account, after, request) = message;
        return admins.InManualScopeAsync<RefundIntakePage>(caller, (account, Guid.Empty), recentMfa: false, lockAccount: false,
            async (_, token) => await store.IntakeAsync(account, after, token, request), ct);
    }
}
