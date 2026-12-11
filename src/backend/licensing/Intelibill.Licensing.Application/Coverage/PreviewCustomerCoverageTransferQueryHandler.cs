using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Previews a coverage transfer under the verified delegation, once its destination and treatment are complete.</summary>
public sealed class PreviewCustomerCoverageTransferQueryHandler(IBillingDelegationAccess access, ICoverageTransferStore store)
{
    public Task<ErrorOr<CoverageTransferPreviewV1>> Handle(PreviewCustomerCoverageTransferQuery message, CancellationToken ct)
    {
        var (proof, source, term, query) = message;
        return access.ExecuteAsync<CoverageTransferPreviewV1>(proof, (scope, token) => IsValid(source, query)
            ? store.PreviewAsync(source, term, scope.ActorId, query, token)
            : Task.FromResult<ErrorOr<CoverageTransferPreviewV1>>(Errors.Coverage.TransferInvalid), ct);
    }

    private static bool IsValid(Guid source, PreviewCoverageTransferV1 q) =>
        q.DestinationAccountId != Guid.Empty && q.DestinationAccountId != source && q.ShopId != Guid.Empty &&
        CoverageTransfersV1.IsTreatment(q.Treatment) &&
        (q.Treatment == CoverageTransfersV1.ReviewedAllocation) == (q.CutoverAt is not null) &&
        (q.CutoverAt is null || EntitlementSnapshotsV1.IsInstant(q.CutoverAt.Value));
}
