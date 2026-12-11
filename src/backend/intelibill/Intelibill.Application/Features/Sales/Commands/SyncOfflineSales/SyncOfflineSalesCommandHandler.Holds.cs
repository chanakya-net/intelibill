using ErrorOr;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.OfflineReconciliation;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

public sealed partial class SyncOfflineSalesCommandHandler
{
    private async Task<(bool Commit, OfflineSaleSyncResultDto Result)> HandleExistingHistoryCaseAsync(
        HeldCase hold,
        ReconciliationIssue existingCase,
        StoredInvoice invoice,
        SyncBatch batch,
        CancellationToken cancellationToken)
    {
        if (licenceFence is not null && licenceHistory is not null)
        {
            var entered = await licenceFence.EnterAsync(hold.ShopId, LicenceAction.Recovery, cancellationToken);
            if (entered.IsError)
            {
                return (false, OfflineSaleSyncHelpers.BuildErrorResult(hold.ClientSaleId, entered.FirstError));
            }

            var (submission, storedSale, lease) = invoice;
            var request = new OfflineSalePostingRequest(
                hold.ShopId, submission.DeviceId, submission.ClientSaleId, storedSale, submission.PayloadHash,
                AttributedUserId: submission.AttributableUserId ?? Guid.Empty,
                RecordedByUserId: hold.CallerUserId, submission.Id, batch.Now, batch.ActiveDiscountRulesById, lease,
                FirstReceivedAt: submission.ReceivedAt, ReceivedPermitId: submission.LicencePermitId,
                ReceivedGrantId: submission.LicenceGrantId, IsExistingHistoryReview: true, ExistingLicence: entered.Value);
            var assess = await licenceHistory.AssessAsync(entered.Value, request, existingHistoryHold: true, cancellationToken);
            if (assess is { Observation: { } obs })
            {
                await varianceAnalyzer.AttachLicenceObservationAsync(
                    existingCase, submission.Id, obs, batch.Now, advanceVersionOnNewObservation: true, cancellationToken);
            }
            if (assess is { Decision: OfflineLicenceHistoryDecision.Denied, Error: { } deniedErr })
            {
                return (true, OfflineSaleSyncHelpers.BuildErrorResult(hold.ClientSaleId, deniedErr));
            }
        }

        return (true, OfflineSaleSyncHelpers.BuildNeedsReviewResult(
            hold.ClientSaleId, Error.Conflict(existingCase.Code, existingCase.Message), VisibleCaseId(hold, existingCase)));
    }

    private async Task RollbackStageSavepointAsync()
    {
        await unitOfWork.RollbackToSavepointAsync(StageSavepoint, CancellationToken.None);
        await unitOfWork.ReleaseSavepointAsync(StageSavepoint, CancellationToken.None);
        unitOfWork.ClearChanges();
    }

    private async Task AbandonAsync(CancellationToken cancellationToken)
    {
        await unitOfWork.RollbackTransactionAsync(cancellationToken);
        unitOfWork.ClearChanges();
    }

    private async Task<OfflineSaleSyncResultDto> RefuseAsync(
        string clientSaleId,
        Error error,
        CancellationToken cancellationToken)
    {
        await AbandonAsync(cancellationToken);
        return OfflineSaleSyncHelpers.BuildErrorResult(clientSaleId, error);
    }

    private async Task<OfflineSaleSyncResultDto> HoldAndCommitAsync(
        HeldCase hold,
        Guid? saleId,
        ReconciliationIssueType issueType,
        Error error,
        CancellationToken cancellationToken)
    {
        var result = await HoldInTransactionAsync(hold, saleId, issueType, error, cancellationToken);
        await unitOfWork.CommitTransactionAsync(cancellationToken);
        return result;
    }

    private async Task<OfflineSaleSyncResultDto> HoldLicenceHistoryAsync(
        HeldCase hold,
        Error error,
        OfflineLicenceObservationFact? observation,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var issue = await varianceAnalyzer.OpenOrAttachLicenceHistoryAsync(
            hold.ShopId, null, hold.ClientSaleId, hold.DeviceId, hold.InvoiceNumber, hold.SubmissionId,
            hold.CaseCreatedByUserId, error, observation, now, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return OfflineSaleSyncHelpers.BuildNeedsReviewResult(
            hold.ClientSaleId, Error.Conflict(issue.Code, issue.Message), VisibleCaseId(hold, issue));
    }

    private async Task<OfflineSaleSyncResultDto> HoldInTransactionAsync(
        HeldCase hold,
        Guid? saleId,
        ReconciliationIssueType issueType,
        Error error,
        CancellationToken cancellationToken,
        OfflineSalePostingOutcome.Held? details = null)
    {
        var caseId = await varianceAnalyzer.AddReviewIssueAsync(
            hold.ShopId,
            saleId,
            hold.ClientSaleId,
            hold.DeviceId,
            issueType,
            error.Code,
            details?.Message ?? error.Description,
            hold.CaseCreatedByUserId,
            cancellationToken,
            hold.InvoiceNumber,
            hold.SubmissionId);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var visibleId = ReconciliationActor.VisibleCreator(hold.CallerRole, hold.CallerUserId) is not { } visibleCreator
            || hold.CaseCreatedByUserId == visibleCreator
            ? (Guid?)caseId
            : null;
        return OfflineSaleSyncHelpers.BuildNeedsReviewResult(hold.ClientSaleId, error, visibleId, details?.Mismatches);
    }

    private static Guid? VisibleCaseId(HeldCase hold, ReconciliationIssue issue) =>
        ReconciliationActor.VisibleCreator(hold.CallerRole, hold.CallerUserId) is not { } visibleCreator
        || issue.CreatedBy == visibleCreator
            ? issue.Id
            : null;

    private static bool IsBlockingPendingHold(ReconciliationIssue pending, bool licenceEnforced) =>
        pending.IssueType is ReconciliationIssueType.ClosedPeriodReview
            or ReconciliationIssueType.TillReview
            or ReconciliationIssueType.ExpiryReview
            or ReconciliationIssueType.LicenseHistoryReview
        || (licenceEnforced && pending.IssueType == ReconciliationIssueType.RecoveryReview);

    private readonly record struct SubmittedReceipt(string PayloadHash, OfflineSaleSyncCommand Command);

    private sealed record HeldCase(
        Guid ShopId,
        string ClientSaleId,
        string DeviceId,
        string InvoiceNumber,
        Guid SubmissionId,
        Guid CaseCreatedByUserId,
        ShopRole CallerRole,
        Guid CallerUserId);
}
