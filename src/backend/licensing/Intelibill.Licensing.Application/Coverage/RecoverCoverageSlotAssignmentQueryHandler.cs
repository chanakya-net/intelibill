using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Recovers the caller's slot assignment request by its operation key under the verified delegation.</summary>
public sealed class RecoverCoverageSlotAssignmentQueryHandler(IBillingDelegationAccess access, ICoverageSlotAssignmentStore store)
{
    public Task<ErrorOr<CoverageSlotAssignmentV1>> Handle(RecoverCoverageSlotAssignmentQuery message, CancellationToken ct)
    {
        var (proof, account, term, key) = message;
        return access.ExecuteAsync<CoverageSlotAssignmentV1>(proof,
            (scope, token) => store.RecoverAsync(account, term, scope.ActorId, key, token), ct);
    }
}
