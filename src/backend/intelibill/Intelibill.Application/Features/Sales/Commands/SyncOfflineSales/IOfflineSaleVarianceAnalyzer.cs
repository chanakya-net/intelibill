using ErrorOr;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

public interface IOfflineSaleVarianceAnalyzer
{
#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    Task<Guid> AddReviewIssueAsync(
        Guid shopId,
        Guid? saleId,
        string clientSaleId,
        string deviceId,
        ReconciliationIssueType issueType,
        string code,
        string message,
        Guid actorUserId,
        CancellationToken cancellationToken,
        string? invoiceNumber = null,
        Guid? offlineSubmissionId = null);
#pragma warning restore IB1004

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    Task<ReconciliationIssue> OpenOrAttachLicenceHistoryAsync(
        Guid shopId,
        Guid? saleId,
        string clientSaleId,
        string deviceId,
        string invoiceNumber,
        Guid offlineSubmissionId,
        Guid createdBy,
        Error reason,
        OfflineLicenceObservationFact? observation,
        DateTimeOffset observedAt,
        CancellationToken cancellationToken);
#pragma warning restore IB1004

    Task AttachLicenceObservationAsync(
        ReconciliationIssue existingCase,
        Guid offlineSubmissionId,
        OfflineLicenceObservationFact observation,
        DateTimeOffset observedAt,
        bool advanceVersionOnNewObservation,
        CancellationToken cancellationToken);

    Task PersistReviewIssuesAsync(
        Guid saleId,
        IEnumerable<ReconciliationIssue> issues,
        CancellationToken cancellationToken);
}
