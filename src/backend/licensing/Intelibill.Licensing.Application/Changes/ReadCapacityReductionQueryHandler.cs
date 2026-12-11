using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Changes;

/// <summary>Reads the term's active scheduled reduction under the verified delegation.</summary>
public sealed class ReadCapacityReductionQueryHandler(IBillingDelegationAccess access, IScheduledCapacityReductionStore store)
{
    public Task<ErrorOr<ScheduledCapacityReductionV1>> Handle(ReadCapacityReductionQuery message, CancellationToken ct)
    {
        var (proof, account, term) = message;
        return access.ExecuteAsync<ScheduledCapacityReductionV1>(proof, async (_, token) =>
            await store.FindActiveScheduleAsync(account, term, token) is { } active
                ? active.Schedule : Errors.Billing.CapacityReductionNotFound, ct);
    }
}
