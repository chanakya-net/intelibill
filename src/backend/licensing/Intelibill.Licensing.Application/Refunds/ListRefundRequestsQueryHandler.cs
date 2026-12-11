using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Refunds;

/// <summary>One page of an account's customer refund requests and their status.</summary>
public sealed class ListRefundRequestsQueryHandler(IBillingDelegationAccess access, IRefundRequestStore store)
{
    public Task<ErrorOr<RefundRequestPageV1>> Handle(ListRefundRequestsQuery message, CancellationToken ct)
    {
        var (proof, account, after) = message;
        return access.ExecuteAsync<RefundRequestPageV1>(proof, async (_, token) =>
            await store.PageAsync(account, after, token), ct);
    }
}
