using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Schedules a coverage replacement under the verified delegation, once its observations and acknowledgements hold.</summary>
public sealed class ScheduleCoverageReplacementCommandHandler(IBillingDelegationAccess access, ICoverageReplacementStore store)
{
    public Task<ErrorOr<CoverageReplacementV1>> Handle(ScheduleCoverageReplacementCommand message, CancellationToken ct)
    {
        var (proof, account, term, command) = message;
        return access.ExecuteAsync<CoverageReplacementV1>(proof,
            (scope, token) => command.OperationKey != Guid.Empty && command.OutgoingShopId != Guid.Empty &&
                command.IncomingShopId != Guid.Empty && command.OutgoingShopId != command.IncomingShopId &&
                command.ObservedCapacity > 0 && command.ObservedMemberAllowance > 0 &&
                EntitlementSnapshotsV1.IsInstant(command.ObservedEffectiveAt) &&
                (command.ObservedPermitDeadline is null || EntitlementSnapshotsV1.IsInstant(command.ObservedPermitDeadline.Value)) &&
                command.AcknowledgedRenewal && command.AcknowledgedPermitWait && command.AcknowledgedShopSelection
                ? store.ScheduleAsync(account, term, scope.ActorId, command, token)
                : Task.FromResult<ErrorOr<CoverageReplacementV1>>(Errors.Coverage.ReplacementInvalid), ct);
    }
}
