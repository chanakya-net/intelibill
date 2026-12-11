using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Features.SupplierReturns.Services;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Time;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Inventory.Commands.ReassignBatchSupplier;

public sealed class ReassignBatchSupplierCommandHandler(
    IUserRepository userRepository,
    IInventoryBatchRepository inventoryBatchRepository,
    IPurchaseReceiptValueRepository purchaseReceiptValueRepository,
    IPaymentReceiptRepository paymentReceiptRepository,
    IShopRepository shopRepository,
    IPostingPeriodPolicy postingPeriodPolicy,
    IBusinessClock businessClock,
    IUnitOfWork unitOfWork,
    ISupplierReturnMutationLock supplierReturnLock,
    IShopLicenceFence licenceFence,
    ILiveSessionAuthority authority,
    BatchSupplierLedgerReassigner ledgerReassigner)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<Success>> HandleAsync(ReassignBatchSupplierCommand command, CancellationToken cancellationToken)
    {
        var actor = await userRepository.GetByIdWithDetailsAsync(command.ActorUserId, cancellationToken);
        if (actor is null)
        {
            return Errors.Auth.UserNotFound;
        }

        var actorMembership = actor.ShopMemberships.FirstOrDefault(sm => sm.ShopId == command.ActiveShopId);
        if (actorMembership is null)
        {
            return Errors.Shop.MembershipNotFound;
        }

        if (actorMembership.Role != ShopRole.Owner)
        {
            return Errors.Supplier.UserIsNotOwner;
        }

        var shop = await shopRepository.GetByIdAsync(command.ActiveShopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        return await PostingTransaction.RunAsync(
            unitOfWork,
            ct => ReassignAsync(command, shop, ct),
            cancellationToken);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<Success>> ReassignAsync(
        ReassignBatchSupplierCommand command,
        Shop shop,
        CancellationToken cancellationToken)
    {
        var licence = await licenceFence.EnterForSessionAsync(
            authority,
            command.Session,
            command.ActorUserId,
            command.ActiveShopId,
            LicenceAction.SourceCorrection,
            cancellationToken);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (licence.Value.CurrentDecision().EnforcedDenial() is { } denial)
        {
            return denial;
        }

        var batchOrError = await LoadReassignableBatchAsync(command, cancellationToken);
        if (batchOrError.IsError)
        {
            return batchOrError.Errors;
        }

        var batch = batchOrError.Value;

        var resolved = await ResolveSupplierAsync(command, batch, cancellationToken);
        if (resolved.IsError)
        {
            return resolved.Errors;
        }

        var (receiptValue, batchEntries, goodsReceivedEntry, newSupplier) = resolved.Value;

        var periodFence = await AuthorizePostingPeriodsAsync(command, shop, batchEntries, cancellationToken);
        if (periodFence.IsError)
        {
            return periodFence.Errors;
        }

        var supplierLock = await TakeReceiptSupplierLockAsync(command, receiptValue, cancellationToken);
        if (supplierLock.IsError)
        {
            return supplierLock.Errors;
        }

        if (licence.Value.CurrentDecision().ExistingSourceDenial(receiptValue?.ReceivedAt ?? batch.CreatedAt) is { } sourceDenial)
        {
            return sourceDenial;
        }

        ledgerReassigner.ReassignLedgerEntries(goodsReceivedEntry, batchEntries, newSupplier.Id);

        if (receiptValue?.HasSupplierReturns == true)
        {
            return Error.Conflict("PurchaseReceipt.HasSupplierReturns", "This receipt has supplier shipments; its supplier cannot change.");
        }

        if (receiptValue is not null)
        {
            receiptValue.ReassignSupplier(newSupplier.Id);
            purchaseReceiptValueRepository.Update(receiptValue);
        }

        batch.AssignSupplier(newSupplier.Id, command.ActorUserId);
        inventoryBatchRepository.Update(batch);

        return await SaveAsync(cancellationToken);
    }

    private sealed record SupplierResolution(
        PurchaseReceiptValue? ReceiptValue,
        IReadOnlyList<SupplierLedgerEntry> BatchEntries,
        SupplierLedgerEntry? GoodsReceivedEntry,
        Supplier NewSupplier);

    private async Task<ErrorOr<SupplierResolution>> ResolveSupplierAsync(
        ReassignBatchSupplierCommand command,
        InventoryBatch batch,
        CancellationToken cancellationToken)
    {
        // Read before the ledger entries: a cost correction writes the receipt and the batch, so one
        // committing after these reads fails the save below instead of being left behind.
        var receiptValue = await purchaseReceiptValueRepository.GetByBatchAsync(
            command.ActiveShopId,
            batch.Id,
            cancellationToken);
        if (receiptValue?.SupplierBillId is not null)
        {
            return Errors.SupplierBill.LotOnBill;
        }

        if (await HasActiveReceiptAllocationsAsync(command, receiptValue, cancellationToken))
        {
            // The allocations belong to the current supplier's payments; moving the payable would strand them.
            return Errors.Payment.DocumentHasAllocations;
        }

        var batchEntries = await ledgerReassigner.LoadBatchEntriesAsync(
            command,
            batch,
            cancellationToken);
        var goodsReceivedEntry = batchEntries.FirstOrDefault(e => e.EntryType == SupplierLedgerEntryType.GoodsReceived);

        var newSupplierOrError = await ledgerReassigner.ResolveNewSupplierAsync(
            command,
            batch,
            goodsReceivedEntry,
            receiptValue,
            cancellationToken);
        if (newSupplierOrError.IsError)
        {
            return newSupplierOrError.Errors;
        }

        var newSupplier = newSupplierOrError.Value;

        return new SupplierResolution(receiptValue, batchEntries, goodsReceivedEntry, newSupplier);
    }

    private async Task<ErrorOr<InventoryBatch>> LoadReassignableBatchAsync(
        ReassignBatchSupplierCommand command,
        CancellationToken cancellationToken)
    {
        var batch = await inventoryBatchRepository.GetByIdAsync(command.BatchId, cancellationToken);
        if (batch is null || batch.ShopId != command.ActiveShopId)
        {
            return Errors.Inventory.BatchNotFound;
        }

        // A voided receipt's payable was reversed against its supplier; moving part of it would
        // leave the new supplier owing for goods that were never kept.
        if (batch.IsVoided)
        {
            return Errors.Inventory.BatchAlreadyVoided;
        }

        return batch;
    }

    private async Task<bool> HasActiveReceiptAllocationsAsync(
        ReassignBatchSupplierCommand command,
        PurchaseReceiptValue? receiptValue,
        CancellationToken cancellationToken) =>
        receiptValue is not null
        && await paymentReceiptRepository.HasActiveAllocationsAsync(
            command.ActiveShopId,
            PaymentAllocationTargetType.SupplierReceipt,
            receiptValue.Id,
            cancellationToken);

    private async Task<ErrorOr<Success>> AuthorizePostingPeriodsAsync(
        ReassignBatchSupplierCommand command,
        Shop shop,
        IReadOnlyList<SupplierLedgerEntry> batchEntries,
        CancellationToken cancellationToken)
    {
        // The posted entries move to another supplier in their own months, so every one of those
        // months (and today, for the batch and receipt rows) must be open.
        var rewrittenEntries = batchEntries
            .Where(e => e.EntryType is SupplierLedgerEntryType.GoodsReceived or SupplierLedgerEntryType.CostAdjusted)
            .ToList();
        var fence = await postingPeriodPolicy.AuthorizeForWriteAsync(
            command.ActiveShopId,
            [businessClock.Today(shop.BusinessTimeZoneId), .. rewrittenEntries.Select(e => e.EntryDate)],
            cancellationToken);
        if (fence.IsError)
        {
            return fence.Errors;
        }

        return Result.Success;
    }

    private async Task<ErrorOr<Success>> TakeReceiptSupplierLockAsync(
        ReassignBatchSupplierCommand command,
        PurchaseReceiptValue? receiptValue,
        CancellationToken cancellationToken)
    {
        // After the period fence and before any row this command writes, so it cannot deadlock with
        // a receipt reversal, which locks the receipt's current supplier first: see
        // SupplierReceiptWriteLock. A batch with no receipt row has nothing a reversal can hold.
        if (receiptValue?.SupplierId is { } receiptSupplierId)
        {
            var supplierLock = await supplierReturnLock.TakeBeforeReceiptWriteAsync(
                command.ActiveShopId,
                receiptSupplierId,
                Errors.Supplier.SupplierNotFound,
                cancellationToken);
            if (supplierLock.IsError)
            {
                return supplierLock.Errors;
            }
        }

        return Result.Success;
    }

    private async Task<ErrorOr<Success>> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (unitOfWork.IsConcurrencyConflict(ex))
        {
            return Errors.Inventory.ConcurrentChange;
        }

        return Result.Success;
    }
}
