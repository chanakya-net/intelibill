using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Features.Sales.DTOs;
using Intelibill.Application.Features.Sales.Services.CreditNotes;
using Intelibill.Application.Features.Sales.Services.Returns;
using Intelibill.Application.Features.Tills;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Commands.RecordSaleReturn;

public sealed class RecordSaleReturnCommandHandler(
    SaleReturnPreparation preparation,
    SaleReturnCreditStaging creditStaging,
    SaleReturnStockPoster stockPoster,
    ISaleReturnMutationCoordinator mutationCoordinator,
    IUnitOfWork unitOfWork,
    IBusinessClock businessClock,
    IShopRepository shops,
    ITillPostingService tills,
    IFinancialOperationExecutor executor,
    BatchDispositionService dispositions,
    IInvoiceNumberAllocator invoiceNumberAllocator)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<Success>> HandleAsync(
        RecordSaleReturnCommand command,
        CancellationToken cancellationToken)
    {
        var member = await shops.GetMembershipAsync(command.ActorUserId, command.ShopId, cancellationToken);
        if (member is null || !member.IsActive)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (member.Role is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Sale.ReturnForbidden;
        }

        var key = FinancialOperationHasher.NormalizeKey(command.OperationKey);
        if (key is not null)
        {
            var result = await executor.ExecuteAsync<SaleReturnOperationOutcome>(
                new(command.ShopId, FinancialOperationType.SaleReturn, key)
                {
                    SuspensionAction = LicenceAction.SourceCorrection,
                },
                command.ActorUserId,
                command.SaleId,
                FinancialOperationHasher.Compute(command with { OperationKey = null }),
                async ct =>
                {
                    Guid? sourceId = null;
                    var posted = await ExecuteAsync(command, ownsTransaction: false, ct, id => sourceId = id);
                    if (posted.IsError)
                    {
                        return posted.Errors;
                    }

                    return new SaleReturnOperationOutcome(
                        sourceId ?? throw new InvalidOperationException("Return source was not recorded."),
                        command.SaleId);
                },
                cancellationToken);
            return result.IsError ? result.Errors : Result.Success;
        }

        return await ExecuteAsync(command, ownsTransaction: true, cancellationToken);
    }
#pragma warning restore CA1062

    private Task<ErrorOr<Success>> ExecuteAsync(
        RecordSaleReturnCommand command,
        bool ownsTransaction,
        CancellationToken ct,
        Action<Guid>? recorded = null)
    {
        // This closure belongs to exactly one transaction attempt; never retain a locked session on the handler.
        TillSession? session = null;
        return mutationCoordinator.ExecuteAsync(
            command.ShopId,
            token => preparation.ResolveSaleTargetAsync(command, ownsTransaction, token),
            async token =>
            {
                var acquired = await AcquireTillSessionAsync(command, token);
                if (acquired.IsError)
                {
                    return acquired.Errors;
                }

                session = acquired.Value;
                return Result.Success;
            },
            (licence, token) => RecordAsync(command, session, licence, token, recorded),
            ownsTransaction,
            ct);
    }

    private async Task<ErrorOr<TillSession?>> AcquireTillSessionAsync(
        RecordSaleReturnCommand command,
        CancellationToken token)
    {
        var gate = await tills.GateAsync(command.ShopId, token);
        if (gate.IsError)
        {
            return gate.Errors;
        }

        if (gate.Value && FinancialOperationHasher.NormalizeKey(command.OperationKey) is null)
        {
            return Errors.Operation.InvalidKey;
        }

        if (!gate.Value && (command.RefundTender is not null || command.RefundConfirmed.HasValue))
        {
            return Errors.Till.Disabled;
        }

        var shop = await shops.GetByIdAsync(command.ShopId, token);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        return await tills.AcquireAsync(
            command.ShopId,
            command.ActorUserId,
            command.Till,
            businessClock.GetBusinessDate(mutationCoordinator.PostingInstant ?? businessClock.UtcNow, shop.BusinessTimeZoneId),
            token);
    }

    private async Task<ErrorOr<Success>> RecordAsync(
        RecordSaleReturnCommand command,
        TillSession? session,
        ShopLicenceLease licence,
        CancellationToken cancellationToken,
        Action<Guid>? recorded = null)
    {
        var processedAt = mutationCoordinator.PostingInstant ?? businessClock.UtcNow;
        var preparedOrError = await preparation.PrepareAsync(command, processedAt, licence, session, cancellationToken);
        if (preparedOrError.IsError)
        {
            return preparedOrError.Errors;
        }

        var prepared = preparedOrError.Value;
        var validated = prepared.Validated;

        // Lock order: sale row (coordinator) -> credit-note series -> inventory batches.
        var gstCreditNoteContext = await AllocateCreditNoteContextAsync(prepared, processedAt, cancellationToken);
        if (gstCreditNoteContext.IsError)
        {
            return gstCreditNoteContext.Errors;
        }

        // The batch lock precedes every inventory read.
        var quarantinedBatchIds = validated.Lines
            .Where(line => line.Batch is not null && line.Disposition?.QuarantinedQuantity > 0)
            .Select(line => line.Batch!.Id);
        await dispositions.LockBatchesAsync(command.ShopId, quarantinedBatchIds, cancellationToken);

        var restored = await stockPoster.RestoreStockAsync(
            command,
            validated,
            prepared.ReturnNumber,
            processedAt,
            cancellationToken);
        if (restored.IsError)
        {
            return restored.Errors;
        }

        var stagedReturn = await StageReturnedStockAsync(command, session, processedAt, prepared, restored.Value, cancellationToken);
        if (stagedReturn.IsError)
        {
            return stagedReturn.Errors;
        }

        var saleReturn = stagedReturn.Value;

        var gstReporting = mutationCoordinator.GstReporting ?? GstReporting.Natural(prepared.BusinessDay.Date);
        var stagedCredits = await creditStaging.StageAsync(
            command,
            prepared,
            saleReturn,
            gstCreditNoteContext.Value,
            gstReporting,
            cancellationToken);
        if (stagedCredits.IsError)
        {
            return stagedCredits.Errors;
        }

        if (session is not null)
        {
            var appended = await AppendTillRefundAsync(command, session, saleReturn.Id, validated, processedAt, cancellationToken);
            if (appended.IsError)
            {
                return appended.Errors;
            }
        }

        return await SaveGuardedAsync(command, licence, validated.Sale, saleReturn.Id, recorded, cancellationToken);
    }

    private async Task<ErrorOr<SaleReturn>> StageReturnedStockAsync(
        RecordSaleReturnCommand command,
        TillSession? session,
        DateTimeOffset processedAt,
        SaleReturnPrepared prepared,
        SaleReturnStockPoster.StockRestoration restored,
        CancellationToken cancellationToken)
    {
        var saleReturnOrError = BuildReturnAggregate(command, prepared, restored, processedAt);
        if (saleReturnOrError.IsError)
        {
            return saleReturnOrError.Errors;
        }

        var saleReturn = saleReturnOrError.Value;
        var stagedStock = await stockPoster.StageRestorationsUnderBatchLockAsync(
            command,
            saleReturn,
            restored.Restorations,
            prepared.BusinessDay,
            processedAt,
            cancellationToken);
        if (stagedStock.IsError)
        {
            return stagedStock.Errors;
        }

        if (session is not null)
        {
            var evidence = saleReturn.RecordRefundEvidence(command.RefundTender, command.RefundConfirmed == true);
            if (evidence.IsError)
            {
                return evidence.Errors;
            }
        }

        return saleReturn;
    }

    private async Task<ErrorOr<CreditNoteIssueContext?>> AllocateCreditNoteContextAsync(
        SaleReturnPrepared prepared,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken)
    {
        var sale = prepared.Validated.Sale;
        if (!CreditNoteDocumentBuilder.WillIssue(sale, prepared.Classification))
        {
            return (CreditNoteIssueContext?)null;
        }

        var original = sale.InvoiceDocument!;
        var timeLimit = CreditNoteTimeLimit.Check(prepared.BusinessDay.Date, original.FiscalYearStart);
        if (timeLimit.IsError)
        {
            return timeLimit.Errors;
        }

        var shop = prepared.Validated.Shop;
        var fiscalYear = FiscalYear.ForBusinessDate(prepared.BusinessDay.Date);
        var series = new InvoiceSeriesKey(
            shop.Id,
            shop.SellerRegistrationKey,
            shop.CreditNoteSeriesCode,
            fiscalYear,
            DocumentNature.CreditNote);
        var allocated = await invoiceNumberAllocator.AllocateAsync(series, cancellationToken);
        if (allocated.IsError)
        {
            return allocated.Errors;
        }

        return new CreditNoteIssueContext(
            shop.CreditNoteSeriesCode,
            allocated.Value,
            processedAt,
            prepared.BusinessDay.Date,
            fiscalYear);
    }

    private static ErrorOr<SaleReturn> BuildReturnAggregate(
        RecordSaleReturnCommand command,
        SaleReturnPrepared prepared,
        SaleReturnStockPoster.StockRestoration restored,
        DateTimeOffset processedAt) =>
        SaleReturn.Record(
            command.ShopId,
            prepared.Validated.Sale.Id,
            prepared.ReturnNumber,
            processedAt,
            prepared.BusinessDay,
            command.ActorUserId,
            command.Notes,
            prepared.Validated.Calculation.TotalRefundAmount,
            prepared.Validated.Calculation.DueReductionAmount,
            prepared.Validated.Calculation.PayoutAmount,
            command.PayoutDestination,
            prepared.Validated.Calculation.TotalTaxableAmount,
            prepared.Validated.Calculation.TotalTaxAmount,
            prepared.Validated.Calculation.CustomerBalanceBefore,
            prepared.Validated.Calculation.CustomerBalanceAfter,
            restored.ReturnLines);

    private Task<ErrorOr<Success>> AppendTillRefundAsync(
        RecordSaleReturnCommand command,
        TillSession session,
        Guid saleReturnId,
        SaleReturnValidationResult validated,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken) =>
        tills.AppendAsync(
            session,
            new(
                TillMovementSource.SaleReturn,
                saleReturnId,
                "refund",
                command.RefundTender is null ? [] : [command.RefundTender],
                -1m,
                processedAt,
                command.OperationKey!.Trim(),
                command.Notes,
                StoreCreditIssued: command.PayoutDestination == ReturnPayoutDestination.CreditNote
                    ? validated.Calculation.PayoutAmount
                    : 0m,
                ReceivableChange: -validated.Calculation.DueReductionAmount),
            command.ActorUserId,
            cancellationToken);

    /// <summary>
    /// Re-checks the actor's role and the source policy around the single save, then reports the new return id.
    /// </summary>
    private async Task<ErrorOr<Success>> SaveGuardedAsync(
        RecordSaleReturnCommand command,
        ShopLicenceLease licence,
        Sale sale,
        Guid saleReturnId,
        Action<Guid>? recorded,
        CancellationToken cancellationToken)
    {
        var currentRole = await shops.GetActiveRoleAsync(command.ActorUserId, command.ShopId, cancellationToken);
        if (currentRole is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (currentRole is not (ShopRole.Owner or ShopRole.Manager))
        {
            return Errors.Sale.ReturnForbidden;
        }

        if (SaleReturnSourcePolicy.Check(licence, sale, businessClock) is { } denied)
        {
            return denied;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (SaleReturnSourcePolicy.Check(licence, sale, businessClock) is { } saveDenied)
        {
            return saveDenied;
        }

        recorded?.Invoke(saleReturnId);
        return Result.Success;
    }
}
