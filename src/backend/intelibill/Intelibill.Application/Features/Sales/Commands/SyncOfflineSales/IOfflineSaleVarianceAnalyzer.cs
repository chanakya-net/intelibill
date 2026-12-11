using ErrorOr;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

public interface IOfflineSaleVarianceAnalyzer
{
    Task<Guid> AddReviewIssueAsync(
        OfflineSaleReference offlineSaleReference,
        (ReconciliationIssueType IssueType, string Code, string Message) issueDetails,
        Guid actorUserId,
        CancellationToken cancellationToken,
        string? invoiceNumber = null,
        Guid? offlineSubmissionId = null);

    Task<ReconciliationIssue> OpenOrAttachLicenceHistoryAsync(
        OfflineSaleReference offlineSaleReference,
        (string InvoiceNumber, Guid OfflineSubmissionId) submission,
        Guid createdBy,
        (Error Reason, OfflineLicenceObservationFact? Observation, DateTimeOffset ObservedAt) observationDetails,
        CancellationToken cancellationToken);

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

public readonly record struct OfflineSaleReference(
    Guid ShopId,
    Guid? SaleId,
    string ClientSaleId,
    string DeviceId);
