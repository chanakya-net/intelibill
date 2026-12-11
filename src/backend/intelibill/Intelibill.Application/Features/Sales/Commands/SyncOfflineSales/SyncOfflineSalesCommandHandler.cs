using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

/// <summary>
/// Syncs a device's queued offline invoices. Each invoice is stored as an envelope before anything
/// else can hold or post it, so every held case points at the exact payload the server received.
/// </summary>
public sealed partial class SyncOfflineSalesCommandHandler(
    IUserRepository userRepository,
    OfflineSaleReceiptReader receiptReader,
    IOfflineSubmissionRepository offlineSubmissionRepository,
    ISaleRepository saleRepository,
    IDiscountRuleRepository discountRuleRepository,
    IOfflineSaleVarianceAnalyzer varianceAnalyzer,
    IReconciliationIssueRepository reconciliationIssueRepository,
    IOfflineSalePoster salePoster,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    IShopLicenceFence? licenceFence = null,
    IOfflineLicenceHistoryAuthority? licenceHistory = null)
{
    private const string StatusCreated = "created";
    private const string StatusSyncedWithWarnings = "SyncedWithWarnings";
    private const string StageSavepoint = "offline_sale_stage";

    private readonly record struct SyncBatch(
        SyncOfflineSalesCommand Command,
        ShopRole ActorRole,
        string DeviceId,
        DateTimeOffset Now,
        IReadOnlyDictionary<Guid, DiscountRule> ActiveDiscountRulesById);

    private readonly record struct StoredInvoice(
        OfflineSubmission Submission,
        OfflineSaleSyncCommand Sale,
        InvoiceLease? Lease);

#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.Recovery)]
    public async Task<ErrorOr<OfflineSalesSyncResponseDto>> HandleAsync(
        SyncOfflineSalesCommand command,
        CancellationToken cancellationToken)
    {
        var actor = await userRepository.GetByIdWithDetailsAsync(command.ActorUserId, cancellationToken);
        if (actor is null)
        {
            return Errors.Auth.UserNotFound;
        }

        var membership = actor.ShopMemberships.FirstOrDefault(sm => sm.ShopId == command.ShopId && sm.IsActive);
        if (membership is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        var deviceId = command.DeviceId.Trim();
        var now = timeProvider.GetUtcNow();
        var activeDiscountRules = await discountRuleRepository.GetActiveByShopAsync(command.ShopId, now, cancellationToken);
        var activeDiscountRulesById = activeDiscountRules.ToDictionary(rule => rule.Id);

        using var deviceAuditScope = receiptReader.BeginDeviceAuditScope(command.ActorUserId, membership.Role, deviceId);
        var results = new List<OfflineSaleSyncResultDto>(command.Sales.Count);
        foreach (var sale in command.Sales)
        {
            var batch = new SyncBatch(command, membership.Role, deviceId, now, activeDiscountRulesById);
            results.Add(await SyncSaleAsync(batch, sale, cancellationToken));
        }

        return new OfflineSalesSyncResponseDto(results);
    }
#pragma warning restore CA1062

    private async Task<OfflineSaleSyncResultDto> SyncSaleAsync(
        SyncBatch batch,
        OfflineSaleSyncCommand sale,
        CancellationToken cancellationToken)
    {
        var command = batch.Command;
        if (OfflineSaleSyncHelpers.CheckIdentity(sale, out var normalizedId, out var invNum) is { } identityError)
        {
            return OfflineSaleSyncHelpers.BuildErrorResult(normalizedId, identityError);
        }

        var (candidate, incomingLease) = await receiptReader.ReadCandidateAsync(
            command, sale, (batch.DeviceId, normalizedId, invNum), batch.Now, cancellationToken);

        var recorded = await CommitReceiptAsync(command.ShopId, batch.DeviceId, candidate, cancellationToken);
        if (recorded.IsError)
        {
            return OfflineSaleSyncHelpers.BuildErrorResult(normalizedId, recorded.FirstError);
        }

        return await ProcessCommittedReceiptAsync(
            batch,
            recorded.Value,
            new SubmittedReceipt(candidate.PayloadHash, sale),
            incomingLease,
            cancellationToken);
    }

    private async Task<ErrorOr<OfflineSubmission>> CommitReceiptAsync(
        Guid shopId,
        string deviceId,
        OfflineSubmission candidate,
        CancellationToken cancellationToken)
    {
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        var open = true;
        try
        {
            var lockOutcome = await offlineSubmissionRepository.LockDeviceIntakeAsync(shopId, deviceId, cancellationToken);
            if (lockOutcome == RowLockOutcome.TimedOut)
            {
                await AbandonAsync(cancellationToken);
                open = false;
                return Errors.Reconciliation.ConcurrentChange;
            }

            var stored = await offlineSubmissionRepository.RecordAsync(candidate, cancellationToken);
            await unitOfWork.CommitTransactionAsync(cancellationToken);
            open = false;
            unitOfWork.ClearChanges();
            return stored;
        }
        finally
        {
            if (open)
            {
                await AbandonAsync(CancellationToken.None);
            }
        }
    }

    private async Task<OfflineSaleSyncResultDto> ProcessCommittedReceiptAsync(
        SyncBatch batch,
        OfflineSubmission initialReceipt,
        SubmittedReceipt submittedReceipt,
        InvoiceLease? incomingLease,
        CancellationToken cancellationToken)
    {
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        var open = true;
        try
        {
            // Every path below commits or abandons the transaction before it returns.
            var result = await ProcessUnderDeviceLockAsync(
                batch,
                initialReceipt,
                submittedReceipt,
                incomingLease,
                cancellationToken);
            open = false;
            return result;
        }
        finally
        {
            if (open)
            {
                await AbandonAsync(CancellationToken.None);
            }
        }
    }

    private async Task<OfflineSaleSyncResultDto> ProcessUnderDeviceLockAsync(
        SyncBatch batch,
        OfflineSubmission initialReceipt,
        SubmittedReceipt submittedReceipt,
        InvoiceLease? incomingLease,
        CancellationToken cancellationToken)
    {
        var command = batch.Command;
        var lockOutcome = await offlineSubmissionRepository.LockDeviceIntakeAsync(
            command.ShopId,
            initialReceipt.DeviceId,
            cancellationToken);
        if (lockOutcome == RowLockOutcome.TimedOut)
        {
            return await RefuseAsync(initialReceipt.ClientSaleId, Errors.Reconciliation.ConcurrentChange, cancellationToken);
        }

        var submission = await offlineSubmissionRepository.GetTrackedByIdAsync(command.ShopId, initialReceipt.Id, cancellationToken)
            ?? initialReceipt;
        var hold = CreateHeldCase(batch, submission);

        var storedSale = OfflineSubmissionPayload.TryReadValidatedSync(
            command.ShopId, submission, submittedReceipt.PayloadHash, submittedReceipt.Command);
        if (storedSale is null)
        {
            return await HoldCorruptedPayloadAsync(hold, batch.Now, cancellationToken);
        }

        var lease = await receiptReader.ResolveEffectiveLeaseAsync(command.ShopId, submission, incomingLease, cancellationToken);

        var invoice = new StoredInvoice(submission, storedSale, lease);
        if (await ScreenSubmissionAsync(batch, hold, invoice, cancellationToken) is { } screened)
        {
            return screened;
        }

        if (lease is null)
        {
            return await HoldAndCommitAsync(hold, null, ReconciliationIssueType.InvoiceConflict,
                Errors.Sale.InvoiceLeaseNotFound, cancellationToken);
        }

        var timingError = OfflineIssueTimingPolicy.Evaluate(lease, storedSale.SoldAt, submission.ReceivedAt);
        if (await ScreenInvoiceAsync(hold, submission, timingError, cancellationToken) is { } invoiceHeld)
        {
            return invoiceHeld;
        }

        // Acquire licence fence once under the device lock so historical assessment runs before any generic hold.
        var fence = await EnterRecoveryFenceAsync(command.ShopId, submission.ClientSaleId, cancellationToken);
        if (fence.Refusal is { } fenceRefused)
        {
            return fenceRefused;
        }

        var fencedLicence = fence.Licence;
        var pending = await FindPendingCaseAsync(command.ShopId, submission.Id, cancellationToken);

        var postingRequest = BuildPostingRequest(batch, submission, storedSale, lease, fencedLicence);

        if (await AssessLicenceHistoryAsync(hold, submission, pending, postingRequest, cancellationToken) is { } historyOutcome)
        {
            return historyOutcome;
        }

        if (pending is not null && IsBlockingPendingHold(pending, fencedLicence?.CurrentDecision().Enforced == true))
        {
            await unitOfWork.CommitTransactionAsync(cancellationToken);
            return OfflineSaleSyncHelpers.BuildNeedsReviewResult(
                submission.ClientSaleId, Error.Conflict(pending.Code, pending.Message), VisibleCaseId(hold, pending));
        }

        if (timingError is { } historicalTiming)
        {
            return await HoldAndCommitAsync(hold, null, ReconciliationIssueType.IssueTimingReview,
                historicalTiming, cancellationToken);
        }

        return await StageAndCommitAsync(hold, submission, postingRequest, batch.Now, cancellationToken);
    }

    private static HeldCase CreateHeldCase(SyncBatch batch, OfflineSubmission submission) =>
        new(
            batch.Command.ShopId,
            submission.ClientSaleId,
            submission.DeviceId,
            submission.InvoiceNumber,
            submission.Id,
            submission.SubmittedByUserId,
            batch.ActorRole,
            batch.Command.ActorUserId);

    /// <summary>Settles an existing history case, a foreign issuer, an already posted sale or a malformed payload.</summary>
    private async Task<OfflineSaleSyncResultDto?> ScreenSubmissionAsync(
        SyncBatch batch,
        HeldCase hold,
        StoredInvoice invoice,
        CancellationToken cancellationToken)
    {
        var command = batch.Command;
        var (submission, storedSale, _) = invoice;
        // Existing canonical history hold wins immediately after authorized receipt capture, including linked envelopes.
        var existingHistory = await reconciliationIssueRepository.FindCanonicalHistoryCaseAsync(
            command.ShopId, submission.Id, includeResolvedTypedCase: false, cancellationToken);
        if (existingHistory is not null)
        {
            return await SettleExistingHistoryCaseAsync(
                hold,
                existingHistory,
                invoice,
                batch,
                cancellationToken);
        }

        // The web client stamps every invoice with its issuer and never sends another user's invoices; one
        // without an issuer, or issued by someone else, is reviewed, never posted as the submitter's.
        if (storedSale.IssuedByUserId != command.ActorUserId)
        {
            return await HoldAndCommitAsync(hold, null, ReconciliationIssueType.ProvenanceReview,
                storedSale.IssuedByUserId is null
                    ? Errors.OfflineReconciliation.ProvenanceUnknown
                    : Errors.OfflineReconciliation.IssuerNotSubmitter,
                cancellationToken);
        }

        var existing = await saleRepository.GetByClientSaleIdAsync(
            command.ShopId,
            submission.DeviceId,
            submission.ClientSaleId,
            cancellationToken);
        if (existing is not null)
        {
            return await SettleExistingSaleAsync(hold, submission, existing, cancellationToken);
        }

        var structure = salePoster.CheckStructure(storedSale);
        if (structure.IsError)
        {
            return await RefuseAsync(submission.ClientSaleId, structure.FirstError, cancellationToken);
        }

        return null;
    }

    /// <summary>Holds an independent timing failure or a reused invoice number; null lets the sale continue.</summary>
    private async Task<OfflineSaleSyncResultDto?> ScreenInvoiceAsync(
        HeldCase hold,
        OfflineSubmission submission,
        Error? timingError,
        CancellationToken cancellationToken)
    {
        if (timingError is { } independentTiming
            && independentTiming.Code != Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code)
        {
            return await HoldAndCommitAsync(hold, null, ReconciliationIssueType.IssueTimingReview,
                independentTiming, cancellationToken);
        }

        if (await saleRepository.GetByInvoiceNumberAsync(hold.ShopId, submission.InvoiceNumber, cancellationToken) is not null)
        {
            return await HoldAndCommitAsync(hold, null, ReconciliationIssueType.InvoiceConflict,
                Errors.Sale.InvoiceNumberAlreadyUsed, cancellationToken);
        }

        return null;
    }

    private async Task<OfflineSaleSyncResultDto> HoldCorruptedPayloadAsync(
        HeldCase hold,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var corrupted = await HoldLicenceHistoryAsync(hold, Errors.OfflineLicenceHistory.EvidenceInvalid,
            new(Errors.OfflineLicenceHistory.EvidenceInvalid.Code, "PayloadCorrupted", "payloadJson"), now, cancellationToken);
        await unitOfWork.CommitTransactionAsync(cancellationToken);
        return corrupted;
    }

    private async Task<OfflineSaleSyncResultDto> StageAndCommitAsync(
        HeldCase hold,
        OfflineSubmission submission,
        OfflineSalePostingRequest postingRequest,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await unitOfWork.CreateSavepointAsync(StageSavepoint, cancellationToken);
        var outcome = await salePoster.StageAsync(postingRequest, cancellationToken);

        if (outcome is OfflineSalePostingOutcome.Held held)
        {
            await RollbackStageSavepointAsync();
            var heldResult = held.IssueType == ReconciliationIssueType.LicenseHistoryReview || held.LicenceObservation is not null
                ? await HoldLicenceHistoryAsync(hold, held.Error, held.LicenceObservation, now, cancellationToken)
                : await HoldInTransactionAsync(hold, null, held.IssueType, held.Error, cancellationToken, held);
            await unitOfWork.CommitTransactionAsync(cancellationToken);
            return heldResult;
        }

        if (outcome is OfflineSalePostingOutcome.Rejected rejected)
        {
            if (string.Equals(rejected.Error.Code, Errors.Licence.SecuritySuspended.Code, StringComparison.Ordinal))
            {
                await RollbackStageSavepointAsync();
                await varianceAnalyzer.OpenOrAttachLicenceHistoryAsync(
                    new(hold.ShopId, null, hold.ClientSaleId, hold.DeviceId), (hold.InvoiceNumber, hold.SubmissionId),
                    hold.CaseCreatedByUserId, (
                            rejected.Error,
                            new(rejected.Error.Code, "SecuritySuspended", "restriction"),
                            now), cancellationToken);
                await unitOfWork.SaveChangesAsync(cancellationToken);
                await unitOfWork.CommitTransactionAsync(cancellationToken);
                return OfflineSaleSyncHelpers.BuildErrorResult(hold.ClientSaleId, rejected.Error);
            }

            await AbandonAsync(cancellationToken);
            return OfflineSaleSyncHelpers.BuildErrorResult(hold.ClientSaleId, rejected.Error);
        }

        var staged = (OfflineSalePostingOutcome.Staged)outcome;
        var saleEntity = staged.Sale;
        submission.LinkSale(saleEntity.Id);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.ReleaseSavepointAsync(StageSavepoint, CancellationToken.None);
            await unitOfWork.CommitTransactionAsync(cancellationToken);
            return PostedResult(hold, staged);
        }
        catch (Exception ex) when (unitOfWork.IsWriteFailure(ex))
        {
            await RollbackStageSavepointAsync();
            var concurrent = await saleRepository.GetByClientSaleIdAsync(hold.ShopId, hold.DeviceId, hold.ClientSaleId, cancellationToken);
            if (concurrent is null)
            {
                var saveErr = OfflineSaleSyncHelpers.GetSaveFailureError(ex);
                if (saveErr.Code == Errors.Sale.InvoiceNumberAlreadyUsed.Code)
                {
                    return await HoldAndCommitAsync(hold, null, ReconciliationIssueType.InvoiceConflict, saveErr, cancellationToken);
                }

                await AbandonAsync(cancellationToken);
                return OfflineSaleSyncHelpers.BuildErrorResult(hold.ClientSaleId, saveErr);
            }

            if (!string.Equals(concurrent.RequestHash, submission.PayloadHash, StringComparison.Ordinal))
            {
                var idem = await HoldInTransactionAsync(hold, concurrent.Id, ReconciliationIssueType.ValidationConflict,
                    Errors.Sale.IdempotencyConflict, cancellationToken);
                await unitOfWork.CommitTransactionAsync(cancellationToken);
                return idem;
            }

            await unitOfWork.CommitTransactionAsync(cancellationToken);
            return OfflineSaleSyncHelpers.BuildDuplicateResult(hold.ClientSaleId, concurrent);
        }
    }

    private static OfflineSaleSyncResultDto PostedResult(HeldCase hold, OfflineSalePostingOutcome.Staged staged)
    {
        var saleEntity = staged.Sale;
        var warnings = staged.Warnings;
        return new OfflineSaleSyncResultDto(
            hold.ClientSaleId,
            warnings.Count > 0 ? StatusSyncedWithWarnings : StatusCreated,
            saleEntity.Id,
            saleEntity.InvoiceNumber,
            [])
        { Warnings = warnings };
    }
}
