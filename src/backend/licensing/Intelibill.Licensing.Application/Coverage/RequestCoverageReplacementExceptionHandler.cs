using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

public sealed class RequestCoverageReplacementExceptionHandler(
    IBillingDelegationAccess access, ICoverageReplacementExceptionStore store)
{
    public Task<ErrorOr<CoverageReplacementExceptionPreviewV1>> ReadAsync(VerifiedBillingDelegation proof,
        Guid account, Guid term, int page, CancellationToken ct) =>
        access.ExecuteAsync<CoverageReplacementExceptionPreviewV1>(proof,
            (_, token) => store.ReadCustomerAsync(account, term, page, token), ct);

    public Task<ErrorOr<CoverageReplacementExceptionV1>> RequestAsync(VerifiedBillingDelegation proof,
        Guid account, Guid term, RequestCoverageReplacementExceptionV1 command, CancellationToken ct) =>
        access.ExecuteAsync<CoverageReplacementExceptionV1>(proof,
            (scope, token) => IsValidRequest(command)
                ? store.RequestAsync(account, term, scope.ActorId, command, token)
                : Task.FromResult<ErrorOr<CoverageReplacementExceptionV1>>(CoverageReplacementExceptionErrors.Invalid), ct);

    public Task<ErrorOr<CoverageReplacementExceptionV1>> RecoverAsync(VerifiedBillingDelegation proof,
        Guid account, Guid term, Guid key, CancellationToken ct) =>
        access.ExecuteAsync<CoverageReplacementExceptionV1>(proof,
            (scope, token) => store.RecoverCustomerAsync(account, term, scope.ActorId, key, token), ct);

    public Task<ErrorOr<CoverageReplacementExceptionV1>> OwnerAsync(VerifiedBillingDelegation proof,
        Guid account, Guid shop, Guid exceptionId, CancellationToken ct) =>
        access.ExecuteAsync<CoverageReplacementExceptionV1>(proof,
            (_, token) => store.OwnerReadAsync(account, shop, exceptionId, token), ct);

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
