using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Inventory.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Inventory.Commands.VoidAdjustment;

public sealed class VoidAdjustmentCommandHandler(
    IUserRepository userRepository,
    IInventoryAdjustmentRepository inventoryAdjustmentRepository,
    IInventoryBatchRepository inventoryBatchRepository,
    IInventoryRepository inventoryRepository,
    IStockTransactionRepository stockTransactionRepository,
    IShopRepository shopRepository,
    IPostingPeriodPolicy postingPeriodPolicy,
    IBusinessClock businessClock,
    IUnitOfWork unitOfWork,
    IShopLicenceFence licenceFence,
    ILiveSessionAuthority authority)
{
    private static readonly VoidAdjustmentCommandValidator Validator = new();

#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<VoidAdjustmentResultDto>> HandleAsync(
        VoidAdjustmentCommand command,
        CancellationToken cancellationToken)
    {
        var validation = Validator.Validate(command);
        if (!validation.IsValid)
        {
            return validation.Errors
                .Select(e => Error.Validation(e.ErrorCode, e.ErrorMessage))
                .ToList();
        }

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

        if (actorMembership.Role is not ShopRole.Owner)
        {
            return Errors.Inventory.UserIsNotOwner;
        }

        var shop = await shopRepository.GetByIdAsync(command.ActiveShopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        return await PostingTransaction.RunAsync(
            unitOfWork,
            ct => VoidAsync(command, shop, ct),
            cancellationToken);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<VoidAdjustmentResultDto>> VoidAsync(
        VoidAdjustmentCommand command,
        Shop shop,
        CancellationToken cancellationToken)
    {
        var licence = await licenceFence.EnterForSessionAsync(authority, command.Session, command.ActorUserId,
            command.ActiveShopId, LicenceAction.SourceCorrection, cancellationToken);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (licence.Value.CurrentDecision().EnforcedDenial() is { } denial)
        {
            return denial;
        }

        var loaded = await LoadAdjustmentAsync(command, cancellationToken);
        if (loaded.IsError)
        {
            return loaded.Errors;
        }

        var adjustment = loaded.Value;

        // The reversal posts today, but it undoes a movement of the adjustment's own business
        // month: both months must be open, lowest first.
        var fence = await postingPeriodPolicy.AuthorizeForWriteAsync(
            command.ActiveShopId,
            [
                businessClock.Today(shop.BusinessTimeZoneId),
                businessClock.GetBusinessDate(adjustment.PerformedAt, shop.BusinessTimeZoneId),
            ],
            cancellationToken);
        if (fence.IsError)
        {
            return fence.Errors;
        }

        var stock = await LoadInventoryAsync(command, adjustment, cancellationToken);
        if (stock.IsError)
        {
            return stock.Errors;
        }

        var (batch, inventory, batchQuantityBefore, inventoryQuantityBefore) = stock.Value;

        if (licence.Value.CurrentDecision().ExistingSourceDenial(adjustment.PerformedAt) is { } sourceDenial)
        {
            return sourceDenial;
        }

        var reversal = ApplyReversal(command, adjustment, batch, inventory);
        if (reversal.IsError)
        {
            return reversal.Errors;
        }

        var (voidedAt, stockTransaction) = reversal.Value;

        inventoryAdjustmentRepository.Update(adjustment);
        inventoryBatchRepository.Update(batch);
        inventoryRepository.Update(inventory);
        await stockTransactionRepository.AddAsync(stockTransaction, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new VoidAdjustmentResultDto(
            adjustment.Id,
            stockTransaction.Id,
            batchQuantityBefore,
            batch.Quantity,
            inventoryQuantityBefore,
            inventory.Quantity,
            voidedAt);
    }

    private async Task<ErrorOr<InventoryAdjustment?>> LoadAdjustmentAsync(
        VoidAdjustmentCommand command,
        CancellationToken cancellationToken)
    {
        var adjustment = await inventoryAdjustmentRepository.GetByIdAsync(command.AdjustmentId, cancellationToken);
        if (adjustment is null || adjustment.ShopId != command.ActiveShopId)
        {
            return Errors.Inventory.AdjustmentNotFound;
        }

        if (adjustment.DispositionChangeId.HasValue)
        {
            return Errors.Expiry.DisposalCannotBeVoided;
        }

        if (adjustment.IsVoided)
        {
            return Errors.Inventory.AdjustmentAlreadyVoided;
        }

        return adjustment;
    }

    private sealed record AdjustmentStock(
        InventoryBatch Batch,
        Domain.Entities.Inventory Inventory,
        decimal BatchQuantityBefore,
        decimal InventoryQuantityBefore);

    private async Task<ErrorOr<AdjustmentStock>> LoadInventoryAsync(
        VoidAdjustmentCommand command,
        InventoryAdjustment adjustment,
        CancellationToken cancellationToken)
    {
        var batch = await inventoryBatchRepository.GetByIdAsync(adjustment.InventoryBatchId, cancellationToken);
        if (batch is null || batch.ShopId != command.ActiveShopId)
        {
            return Errors.Inventory.BatchNotFound;
        }

        if (batch.IsVoided)
        {
            return Errors.Inventory.BatchAlreadyVoided;
        }

        var inventory = await inventoryRepository.GetByItemAsync(command.ActiveShopId, adjustment.ItemId, cancellationToken);
        if (inventory is null)
        {
            return Errors.Inventory.InventoryAggregateNotFound;
        }

        var batchQuantityBefore = batch.Quantity;
        var inventoryQuantityBefore = inventory.Quantity;
        var stockPrecheck = EnsureReversalWillNotMakeStockNegative(adjustment, batch, inventory);
        if (stockPrecheck.IsError)
        {
            return stockPrecheck.Errors;
        }

        return new AdjustmentStock(batch, inventory, batchQuantityBefore, inventoryQuantityBefore);
    }

    private ErrorOr<(DateTimeOffset VoidedAt, StockTransaction StockTransaction)> ApplyReversal(
        VoidAdjustmentCommand command,
        InventoryAdjustment adjustment,
        InventoryBatch batch,
        Domain.Entities.Inventory inventory)
    {
        var stockUpdate = ApplyStockReversal(adjustment, batch, inventory, command.ActorUserId);
        if (stockUpdate.IsError)
        {
            return stockUpdate.Errors;
        }

        var voidedAt = businessClock.UtcNow;
        var reversalQuantity = adjustment.Direction == InventoryAdjustmentDirection.Decrease
            ? adjustment.Quantity
            : -adjustment.Quantity;
        var stockTransaction = StockTransaction.Create(
            command.ActiveShopId,
            adjustment.ItemId,
            adjustment.InventoryBatchId,
            StockTransactionType.Reversal,
            reversalQuantity,
            adjustment.AdjustmentNumber,
            command.Reason,
            voidedAt,
            command.ActorUserId,
            command.ActorUserId);

        if (stockTransaction.IsError)
        {
            return stockTransaction.Errors;
        }

        var voidResult = adjustment.Void(voidedAt, command.ActorUserId, command.Reason, stockTransaction.Value.Id);
        if (voidResult.IsError)
        {
            return voidResult.Errors;
        }

        return (voidedAt, stockTransaction.Value);
    }

    private static ErrorOr<Success> ApplyStockReversal(
        InventoryAdjustment adjustment,
        InventoryBatch batch,
        Intelibill.Domain.Entities.Inventory inventory,
        Guid actorUserId)
    {
        if (adjustment.Direction == InventoryAdjustmentDirection.Decrease)
        {
            var batchUpdate = batch.AddQuantity(adjustment.Quantity, actorUserId);
            if (batchUpdate.IsError)
            {
                return batchUpdate.Errors;
            }

            var inventoryUpdate = inventory.AddQuantity(adjustment.Quantity, actorUserId);
            return inventoryUpdate.IsError ? inventoryUpdate.Errors : Result.Success;
        }

        var subtractBatch = batch.SubtractQuantity(adjustment.Quantity, actorUserId);
        if (subtractBatch.IsError)
        {
            return subtractBatch.Errors;
        }

        var subtractInventory = inventory.SubtractQuantity(adjustment.Quantity, actorUserId);
        return subtractInventory.IsError ? subtractInventory.Errors : Result.Success;
    }

    private static ErrorOr<Success> EnsureReversalWillNotMakeStockNegative(
        InventoryAdjustment adjustment,
        InventoryBatch batch,
        Intelibill.Domain.Entities.Inventory inventory)
    {
        if (adjustment.Direction == InventoryAdjustmentDirection.Decrease)
        {
            return Result.Success;
        }

        if (adjustment.Quantity > batch.UnquarantinedQuantity)
        {
            return Error.Validation("InventoryBatch.InsufficientStock", "Insufficient stock in batch.");
        }

        if (adjustment.Quantity > inventory.Quantity)
        {
            return Errors.Inventory.InsufficientStock;
        }

        return Result.Success;
    }
}
