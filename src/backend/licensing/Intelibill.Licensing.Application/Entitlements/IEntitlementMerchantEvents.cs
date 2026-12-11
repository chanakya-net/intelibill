using ErrorOr;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;

namespace Intelibill.Licensing.Application.Entitlements;

/// <summary>
/// Records the merchant's signed entitlement events. Each takes the decoded event, the exact signed body and the service
/// assertion verified for it, and records the event once under the account fence.
/// </summary>
public interface IEntitlementMerchantEvents
{
    Task<ErrorOr<Success>> TransferReceiptAsync(
        TransferReceiptV1 r,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct);

    Task<ErrorOr<Success>> CoverageTransferConsentAsync(
        CoverageTransferShopConsentV1 c,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct);

    Task<ErrorOr<Success>> CoverageExceptionConsentAsync(
        CoverageReplacementExceptionConsentV1 c,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct);

    Task<ErrorOr<Success>> CoverageExceptionReceiptAsync(
        CoverageExceptionReceiptV1 ack,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct);

    Task<ErrorOr<Success>> ReplacementConsentAsync(
        ReplacementConsentV1 c,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct);

    Task<ErrorOr<Success>> SlotConsentAsync(
        CoverageSlotConsentV1 c,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct);

    Task<ErrorOr<Success>> ReductionAsync(
        ReductionReceiptV1 ack,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct);

    Task<ErrorOr<Success>> CapacityAsync(
        CapacityReceiptV1 ack,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct);

    Task<ErrorOr<Success>> AcknowledgeAsync(
        EntitlementAcknowledgementV1 ack,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct);

    Task<ErrorOr<Success>> ReconcileAsync(
        EntitlementReconciliationV1 request,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct);

    Task<ErrorOr<Success>> ObserveDeviceAsync(
        OfflineDeviceObservationV1 seen,
        byte[] body,
        VerifiedServiceAssertion proof,
        CancellationToken ct);
}
