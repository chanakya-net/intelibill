using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Changes;

/// <summary>One page of the shops a scheduled reduction froze, bound to its account, term and schedule.</summary>
public sealed class ReadCapacityReductionShopsQueryHandler(IBillingDelegationAccess access, IScheduledCapacityReductionStore store)
{
    public Task<ErrorOr<CapacityReductionShopPageV1>> Handle(ReadCapacityReductionShopsQuery message, CancellationToken ct)
    {
        var (proof, account, term, schedule, after) = message;
        return access.ExecuteAsync<CapacityReductionShopPageV1>(proof, async (_, token) =>
            await store.ScheduleShopsPageAsync(account, term, schedule, after, token) is { } page
                ? page : Errors.Billing.CapacityReductionNotFound, ct);
    }
}
