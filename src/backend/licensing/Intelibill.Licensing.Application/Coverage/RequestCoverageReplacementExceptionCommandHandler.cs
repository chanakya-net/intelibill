using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Records an early replacement exception request under the verified delegation, once its proposal is consistent.</summary>
public sealed class RequestCoverageReplacementExceptionCommandHandler(
    IBillingDelegationAccess access, ICoverageReplacementExceptionStore store)
{
    public Task<ErrorOr<CoverageReplacementExceptionV1>> Handle(RequestCoverageReplacementExceptionCommand message,
        CancellationToken ct)
    {
        var (proof, account, term, command) = message;
        return access.ExecuteAsync<CoverageReplacementExceptionV1>(proof,
            (scope, token) => IsValidRequest(command)
                ? store.RequestAsync(account, term, scope.ActorId, command, token)
                : Task.FromResult<ErrorOr<CoverageReplacementExceptionV1>>(Errors.Coverage.ExceptionInvalid), ct);
    }

    private static bool IsValidRequest(RequestCoverageReplacementExceptionV1 c) =>
        c.OperationKey != Guid.Empty && c.OutgoingShopId != Guid.Empty && c.IncomingShopId != Guid.Empty &&
        c.OutgoingShopId != c.IncomingShopId && c.ObservedCapacity > 0 && c.ObservedMemberAllowance > 0 &&
        EntitlementSnapshotsV1.IsInstant(c.RequestedEarlyStartAt) &&
        EntitlementSnapshotsV1.IsInstant(c.ProposedPaidCutoverAt) &&
        EntitlementSnapshotsV1.IsInstant(c.ObservedNormalRenewalAt) &&
        c.RequestedEarlyStartAt <= c.ProposedPaidCutoverAt &&
        c.ProposedPaidCutoverAt < c.ObservedNormalRenewalAt &&
        CoverageReplacementExceptionsV1.IsDisposition(c.OverlapDisposition) &&
        (c.OverlapDisposition != CoverageReplacementExceptionsV1.CourtesyBridgeDisposition ||
            c.RequestedEarlyStartAt < c.ProposedPaidCutoverAt) &&
        (c.ObservedPermitDeadline is null ||
            (EntitlementSnapshotsV1.IsInstant(c.ObservedPermitDeadline.Value) &&
             c.ProposedPaidCutoverAt >= c.ObservedPermitDeadline.Value)) &&
        CoverageReplacementExceptionsV1.NormalizeReason(c.Reason) is not null &&
        c.AcknowledgedShopSelection && c.AcknowledgedRemainingAccessAllocation &&
        c.AcknowledgedExistingPermits && c.AcknowledgedUnknownDisconnectedQueues;
}
