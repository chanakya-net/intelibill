using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Records a slot assignment request under the verified delegation, once its acknowledgements are complete.</summary>
public sealed class AssignCoverageSlotCommandHandler(IBillingDelegationAccess access, ICoverageSlotAssignmentStore store)
{
    public Task<ErrorOr<CoverageSlotAssignmentV1>> Handle(AssignCoverageSlotCommand message, CancellationToken ct)
    {
        var (proof, account, term, command) = message;
        return access.ExecuteAsync<CoverageSlotAssignmentV1>(proof,
            (scope, token) => command.OperationKey != Guid.Empty && command.ShopId != Guid.Empty &&
                command.AcknowledgedSharedEnd && command.AcknowledgedNoNewFee && command.ObservedCapacity > 0
                ? store.RequestAsync(account, term, scope.ActorId, command, token)
                : Task.FromResult<ErrorOr<CoverageSlotAssignmentV1>>(Errors.Coverage.SlotInvalid), ct);
    }
}
