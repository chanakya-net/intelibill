using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Changes;

/// <summary>Recovers the caller's scheduled reduction by its operation key under the verified delegation.</summary>
public sealed class RecoverCapacityReductionQueryHandler(IBillingDelegationAccess access, IScheduledCapacityReductionStore store)
{
    public Task<ErrorOr<ScheduledCapacityReductionV1>> Handle(RecoverCapacityReductionQuery message, CancellationToken ct)
    {
        var (proof, account, term, operationKey) = message;
        return access.ExecuteAsync<ScheduledCapacityReductionV1>(proof, async (_, token) =>
            await store.FindScheduleByOperationAsync(account, operationKey, token) is { } stored &&
            stored.ActorId == proof.ActorId && stored.Schedule.TermId == term
                ? stored.Schedule : Errors.Billing.CapacityReductionNotFound, ct);
    }
}
