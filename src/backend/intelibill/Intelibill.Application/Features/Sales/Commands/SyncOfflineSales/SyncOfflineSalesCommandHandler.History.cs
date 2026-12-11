using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

public sealed partial class SyncOfflineSalesCommandHandler
{
    private async Task<OfflineSaleSyncResultDto> SettleExistingHistoryCaseAsync(
        HeldCase hold,
        ReconciliationIssue existingHistory,
        StoredInvoice invoice,
        SyncBatch batch,
        CancellationToken cancellationToken)
    {
        var outcome = await HandleExistingHistoryCaseAsync(
            hold, existingHistory, invoice, batch, cancellationToken);
        if (outcome.Commit)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        else
        {
            await AbandonAsync(cancellationToken);
        }
        return outcome.Result;
    }

    private async Task<OfflineSaleSyncResultDto> SettleExistingSaleAsync(
        HeldCase hold,
        OfflineSubmission submission,
        Sale existing,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(existing.RequestHash, submission.PayloadHash, StringComparison.Ordinal))
        {
            return await HoldAndCommitAsync(hold, existing.Id, ReconciliationIssueType.ValidationConflict,
                Errors.Sale.IdempotencyConflict, cancellationToken);
        }

        if (submission.SaleId is null)
        {
            submission.LinkSale(existing.Id);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        await unitOfWork.CommitTransactionAsync(cancellationToken);
        return OfflineSaleSyncHelpers.BuildDuplicateResult(submission.ClientSaleId, existing);
    }

    private async Task<(ShopLicenceLease? Licence, OfflineSaleSyncResultDto? Refusal)> EnterRecoveryFenceAsync(
        Guid shopId,
        string clientSaleId,
        CancellationToken cancellationToken)
    {
        if (licenceFence is null)
        {
            return (null, null);
        }

        var entered = await licenceFence.EnterAsync(shopId, LicenceAction.Recovery, cancellationToken);
        if (entered.IsError)
        {
            return (null, await RefuseAsync(clientSaleId, entered.FirstError, cancellationToken));
        }

        return (entered.Value, null);
    }

    private async Task<ReconciliationIssue?> FindPendingCaseAsync(
        Guid shopId,
        Guid submissionId,
        CancellationToken cancellationToken) =>
        await reconciliationIssueRepository.FindUnresolvedPrePostingByEnvelopeAsync(shopId, submissionId, cancellationToken)
            ?? await reconciliationIssueRepository.FindUnresolvedByEnvelopeAsync(shopId, submissionId, cancellationToken);

    private static OfflineSalePostingRequest BuildPostingRequest(
        SyncBatch batch,
        OfflineSubmission submission,
        OfflineSaleSyncCommand storedSale,
        InvoiceLease lease,
        ShopLicenceLease? fencedLicence) =>
        new(
            batch.Command.ShopId,
            submission.DeviceId,
            submission.ClientSaleId,
            storedSale,
            submission.PayloadHash,
            AttributedUserId: batch.Command.ActorUserId,
            RecordedByUserId: batch.Command.ActorUserId,
            submission.Id,
            batch.Now,
            batch.ActiveDiscountRulesById,
            lease,
            FirstReceivedAt: submission.ReceivedAt,
            ReceivedPermitId: submission.LicencePermitId,
            ReceivedGrantId: submission.LicenceGrantId,
            IsExistingHistoryReview: false,
            ExistingLicence: fencedLicence);

    /// <summary>Returns the settled result when licence history denies or holds the sale; null lets it continue.</summary>
    private async Task<OfflineSaleSyncResultDto?> AssessLicenceHistoryAsync(
        HeldCase hold,
        OfflineSubmission submission,
        ReconciliationIssue? pending,
        OfflineSalePostingRequest postingRequest,
        CancellationToken cancellationToken)
    {
        var now = postingRequest.Now;
        if (postingRequest.ExistingLicence is not { } activeLicence || licenceHistory is null)
        {
            return null;
        }

        var assess = await licenceHistory.AssessAsync(activeLicence, postingRequest, existingHistoryHold: false, cancellationToken);
        if (assess is { Decision: OfflineLicenceHistoryDecision.Denied, Error: { } deniedErr })
        {
            await varianceAnalyzer.OpenOrAttachLicenceHistoryAsync(
                new(hold.ShopId, null, hold.ClientSaleId, hold.DeviceId), (hold.InvoiceNumber, hold.SubmissionId),
                hold.CaseCreatedByUserId, (deniedErr, assess.Observation, now), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitTransactionAsync(cancellationToken);
            return OfflineSaleSyncHelpers.BuildErrorResult(submission.ClientSaleId, deniedErr);
        }

        if (assess is { Decision: OfflineLicenceHistoryDecision.Hold, Error: { } holdErr })
        {
            if (pending is not null)
            {
                if (assess.Observation is not null)
                {
                    await varianceAnalyzer.AttachLicenceObservationAsync(
                        pending,
                        hold.SubmissionId,
                        assess.Observation,
                        now,
                        advanceVersionOnNewObservation: true,
                        cancellationToken);
                }
                await unitOfWork.SaveChangesAsync(cancellationToken);
                await unitOfWork.CommitTransactionAsync(cancellationToken);
                return OfflineSaleSyncHelpers.BuildNeedsReviewResult(
                    hold.ClientSaleId, Error.Conflict(pending.Code, pending.Message), VisibleCaseId(hold, pending));
            }

            var heldHistory = await HoldLicenceHistoryAsync(hold, holdErr, assess.Observation, now, cancellationToken);
            await unitOfWork.CommitTransactionAsync(cancellationToken);
            return heldHistory;
        }

        return null;
    }
}
