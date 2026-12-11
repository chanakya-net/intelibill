using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.OfflineReconciliation.DTOs;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.OfflineReconciliation.Commands.SubmitRecoveryBundle;

public sealed partial class SubmitRecoveryBundleCommandHandler
{
    private async Task<ErrorOr<RecoveryInvoiceResultDto>> AttachToExistingHistoryAsync(
        HeldInvoice held,
        ReviewInput review,
        ReconciliationIssue existingHistory,
        CancellationToken cancellationToken)
    {
        var assess = await AssessLicenceAsync(
            review.FencedLicence,
            (review.Submission, review.StoredSale, review.Lease),
            review.Now,
            existingHistoryHold: true,
            cancellationToken);
        if (assess is { Decision: OfflineLicenceHistoryDecision.Denied, Error: { } deniedErr })
        {
            return deniedErr;
        }

        if (assess is { Observation: { } obs })
        {
            await varianceAnalyzer.AttachLicenceObservationAsync(
                existingHistory, review.Submission.Id, obs, review.Now, advanceVersionOnNewObservation: true, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        return ExistingCaseResult(held, existingHistory);
    }

    private async Task<ErrorOr<RecoveryInvoiceResultDto>> AttachToOpenCaseAsync(
        HeldInvoice held,
        ReviewInput review,
        ReconciliationIssue open,
        CancellationToken cancellationToken)
    {
        var assess = await AssessLicenceAsync(
            review.FencedLicence,
            (review.Submission, review.StoredSale, review.Lease),
            review.Now,
            existingHistoryHold: false,
            cancellationToken);
        if (assess is { Decision: OfflineLicenceHistoryDecision.Denied, Error: { } deniedErr })
        {
            return deniedErr;
        }

        if (assess is { Decision: OfflineLicenceHistoryDecision.Hold, Observation: { } obs })
        {
            await varianceAnalyzer.AttachLicenceObservationAsync(
                open, review.Submission.Id, obs, review.Now, advanceVersionOnNewObservation: true, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        return ExistingCaseResult(held, open);
    }

    private async Task<RecoveryInvoiceResultDto> ResolveAlreadyPostedAsync(
        HeldInvoice held,
        OfflineSubmission submission,
        Sale existing,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(existing.RequestHash, submission.PayloadHash, StringComparison.Ordinal))
        {
            return await OpenCaseAsync(
                held,
                existing.Id,
                (ReconciliationIssueType.ValidationConflict, Errors.Sale.IdempotencyConflict, null, null),
                cancellationToken);
        }

        if (submission.SaleId is null)
        {
            submission.LinkSale(existing.Id);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        return new RecoveryInvoiceResultDto(
            submission.ClientSaleId,
            submission.InvoiceNumber,
            RecoveryInvoiceStatus.AlreadyPosted,
            null,
            existing.Id,
            []);
    }

    /// <summary>
    /// A fresh envelope with no prior case or posted sale: assesses licence history and files the first
    /// failing review, or the generic recovery review when nothing else applies.
    /// </summary>
    private async Task<ErrorOr<RecoveryInvoiceResultDto>> FileForReviewAsync(
        HeldInvoice held,
        ReviewInput review,
        CancellationToken cancellationToken)
    {
        var submission = review.Submission;
        var storedSale = review.StoredSale;

        var historyAssess = await AssessLicenceAsync(
            review.FencedLicence, (
                    submission,
                    storedSale,
                    review.Lease), review.Now, existingHistoryHold: false, cancellationToken);
        if (historyAssess is { Decision: OfflineLicenceHistoryDecision.Denied, Error: { } historyDenied })
        {
            return historyDenied;
        }

        var pendingObs = historyAssess is { Decision: OfflineLicenceHistoryDecision.Hold } ? historyAssess.Observation : null;

        if (submission.AttributableUserId is null)
        {
            var reason = submission.AssertedIssuerUserId is null
                ? Errors.OfflineReconciliation.ProvenanceUnknown
                : Errors.OfflineReconciliation.IssuerUnverified;
            return await EscalateCaseAsync(held, reason, pendingObs, cancellationToken);
        }

        if (OfflineSaleSyncHelpers.CheckArithmetic(storedSale) is { } arithmetic)
        {
            return await OpenCaseAsync(
                held,
                null,
                (arithmetic.IssueType, arithmetic.Error, arithmetic.Message, pendingObs),
                cancellationToken);
        }

        var expiry = await expiryAuthority.ValidateFrozenAsync(held.Context.ShopId, storedSale, review.Now, cancellationToken);
        if (expiry.IsError)
        {
            return await OpenCaseAsync(
                held,
                null,
                (ReconciliationIssueType.ExpiryReview, expiry.FirstError, null, pendingObs),
                cancellationToken);
        }

        if (OfflineIssueTimingPolicy.Evaluate(review.Lease, storedSale.SoldAt, submission.ReceivedAt) is { } timing
            && timing.Code != Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code)
        {
            return await OpenCaseAsync(
                held,
                null,
                (ReconciliationIssueType.IssueTimingReview, timing, null, pendingObs),
                cancellationToken);
        }

        if (historyAssess is { Decision: OfflineLicenceHistoryDecision.Hold, Error: { } holdErr })
        {
            return await OpenLicenceHistoryAsync(held, holdErr, historyAssess.Observation, cancellationToken);
        }

        return await OpenCaseAsync(
            held,
            null,
            (ReconciliationIssueType.RecoveryReview, Errors.OfflineReconciliation.RecoveryReviewRequired, null, null),
            cancellationToken);
    }

    private async Task<OfflineLicenceHistoryResult?> AssessLicenceAsync(
        ShopLicenceLease? fencedLicence,
        (OfflineSubmission Submission, OfflineSaleSyncCommand Sale, InvoiceLease Lease) submittedInvoice,
        DateTimeOffset now,
        bool existingHistoryHold,
        CancellationToken cancellationToken)
    {
        var (submission, storedSale, lease) = submittedInvoice;

        if (fencedLicence is not { } licence || licenceHistory is null)
        {
            return null;
        }

        var request = new OfflineSalePostingRequest(
            submission.ShopId,
            submission.DeviceId,
            submission.ClientSaleId,
            storedSale,
            submission.PayloadHash,
            AttributedUserId: submission.AttributableUserId ?? Guid.Empty,
            RecordedByUserId: submission.SubmittedByUserId,
            submission.Id,
            now,
            new Dictionary<Guid, DiscountRule>(),
            lease,
            FirstReceivedAt: submission.ReceivedAt,
            ReceivedPermitId: submission.LicencePermitId,
            ReceivedGrantId: submission.LicenceGrantId,
            IsExistingHistoryReview: existingHistoryHold,
            ExistingLicence: licence);
        return await licenceHistory.AssessAsync(licence, request, existingHistoryHold, cancellationToken);
    }

    private async Task<RecoveryInvoiceResultDto> OpenLicenceHistoryAsync(
        HeldInvoice held,
        Error reason,
        OfflineLicenceObservationFact? observation,
        CancellationToken cancellationToken)
    {
        var issue = await varianceAnalyzer.OpenOrAttachLicenceHistoryAsync(
            new(held.Context.ShopId, null, held.ClientSaleId, held.Context.DeviceId), (
                    held.InvoiceNumber,
                    held.SubmissionId), held.CaseCreatedByUserId, (reason, observation, held.Now), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        var status = issue.Status == ReconciliationCaseStatus.Escalated
            ? RecoveryInvoiceStatus.Escalated
            : RecoveryInvoiceStatus.ReviewOpened;
        return new(held.ClientSaleId, held.InvoiceNumber, status, issue.Id, null, [new OfflineSaleSyncErrorDto(issue.Code, issue.Message)]);
    }

    private async Task<RecoveryInvoiceResultDto> OpenCaseAsync(
        HeldInvoice held,
        Guid? saleId,
        (ReconciliationIssueType IssueType, Error Reason, string? Message, OfflineLicenceObservationFact? Observation) caseReason,
        CancellationToken cancellationToken)
    {
        var (issueType, reason, message, licenceObservation) = caseReason;

        var caseId = await FileCaseAsync(held, saleId, issueType, reason, message, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (licenceObservation is not null && await issueRepository.GetByIdAsync(caseId, cancellationToken) is { } issue)
        {
            await varianceAnalyzer.AttachLicenceObservationAsync(
                issue, held.SubmissionId, licenceObservation, held.Now, advanceVersionOnNewObservation: false, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        return HeldResult(held, RecoveryInvoiceStatus.ReviewOpened, caseId, reason);
    }

    private async Task<RecoveryInvoiceResultDto> EscalateCaseAsync(
        HeldInvoice held,
        Error reason,
        OfflineLicenceObservationFact? licenceObservation,
        CancellationToken cancellationToken)
    {
        var context = held.Context;
        var caseId = await FileCaseAsync(held, null, ReconciliationIssueType.ProvenanceReview, reason, null, cancellationToken);

        var issue = await issueRepository.GetByIdAsync(caseId, cancellationToken);
        if (issue is { Status: ReconciliationCaseStatus.Open } && !issue.Escalate(context.OperatorUserId, held.Now).IsError)
        {
            await caseEventRepository.AddAsync(
                ReconciliationCaseEvent.Record(
                    context.ShopId, caseId, ReconciliationAction.Escalate,
                    ReconciliationCaseStatus.Open, ReconciliationCaseStatus.Escalated,
                    context.OperatorUserId, reason.Description, linkedOperationId: null, context.OperationKey, held.Now),
                cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (licenceObservation is not null && issue is not null)
        {
            await varianceAnalyzer.AttachLicenceObservationAsync(
                issue, held.SubmissionId, licenceObservation, held.Now, advanceVersionOnNewObservation: false, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        return HeldResult(held, RecoveryInvoiceStatus.Escalated, caseId, reason);
    }

    private Task<Guid> FileCaseAsync(
        HeldInvoice held,
        Guid? saleId,
        ReconciliationIssueType issueType,
        Error reason,
        string? message,
        CancellationToken cancellationToken) =>
        varianceAnalyzer.AddReviewIssueAsync(
            new(held.Context.ShopId, saleId, held.ClientSaleId, held.Context.DeviceId),
            (issueType, reason.Code, message ?? reason.Description), held.CaseCreatedByUserId,
            cancellationToken, held.InvoiceNumber, held.SubmissionId);

    private static RecoveryInvoiceResultDto ExistingCaseResult(HeldInvoice held, ReconciliationIssue open) =>
        new(held.ClientSaleId, held.InvoiceNumber,
            open.Status == ReconciliationCaseStatus.Escalated ? RecoveryInvoiceStatus.Escalated : RecoveryInvoiceStatus.ReviewOpened,
            open.Id, null, [new OfflineSaleSyncErrorDto(open.Code, open.Message)]);

    private static RecoveryInvoiceResultDto HeldResult(HeldInvoice held, string status, Guid caseId, Error reason) =>
        new(held.ClientSaleId, held.InvoiceNumber, status, caseId, null, [new OfflineSaleSyncErrorDto(reason.Code, reason.Description)]);
}
